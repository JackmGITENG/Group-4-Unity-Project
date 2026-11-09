using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace EOSAT1
{
    /// <summary>
    /// Put this on the Earth sphere. In Play mode it swaps Unity's low-poly sphere for a high-resolution
    /// WGS84 ellipsoid whose texture mapping is known exactly, so an equirectangular Earth map lands in the right place.
    ///
    /// Local axes = AxisConverter applied to the Earth-fixed (ECEF) frame, which is what VizController's GMST rotation expects:
    ///   local +X  ->  latitude 0, longitude 0 (Greenwich on the equator)    ECEF +X
    ///   local +Y  ->  North Pole                                              ECEF +Z
    ///   local +Z  ->  latitude 0, longitude 90 E                              ECEF +Y
    ///
    /// Texture: equirectangular (plate carree) map, 180 W at the left edge, Greenwich in the middle, north at the top
    /// (the layout of NASA's Blue Marble). u = (lon + 180) / 360, v = (lat + 90) / 180, with lat = geodetic latitude,
    /// which is how maps are drawn.
    ///
    /// Size: equatorial radius 0.5 local units, the same as Unity's sphere, so the existing SphereCollider still fits and
    /// VizController scales the object to the equatorial diameter (2 x 6378.137 km).
    ///
    /// Why not Unity's own sphere: it has 24 segments around, so from 500 km up the horizon would be off by tens of km,
    /// and its texture seam and orientation are not documented.
    /// </summary>
    [RequireComponent(typeof(MeshFilter))]
    public class EarthMesh : MonoBehaviour
    {
        public const float EquatorialRadiusKm = 6378.137f;       // WGS84
        public const double Flattening = 1.0 / 298.257223563;    // WGS84
        public static readonly double E2 = Flattening * (2.0 - Flattening);

        [Tooltip("Segments around the equator. 512 keeps the horizon within about 0.1 km of the true shape.")]
        [Range(64, 1024)] public int longitudeSegments = 512;
        [Tooltip("Segments from pole to pole.")]
        [Range(32, 512)] public int latitudeSegments = 256;
        [Tooltip("On: WGS84 ellipsoid (poles 21 km lower than the equator), as real maps assume. Off: perfect sphere.")]
        public bool wgs84Shape = true;

        public Mesh GeneratedMesh { get; private set; }

        Mesh originalMesh;

        void Awake()
        {
            var filter = GetComponent<MeshFilter>();
            originalMesh = filter.sharedMesh;
            GeneratedMesh = Build(longitudeSegments, latitudeSegments, wgs84Shape);
            filter.sharedMesh = GeneratedMesh;
        }

        void OnDestroy()
        {
            var filter = GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh == GeneratedMesh) filter.sharedMesh = originalMesh;
            if (GeneratedMesh != null) Destroy(GeneratedMesh);
        }

        static Mesh Build(int nLon, int nLat, bool ellipsoid)
        {
            double a = 0.5;
            double e2 = ellipsoid ? E2 : 0.0;
            int cols = nLon + 1;
            int vCount = cols * (nLat + 1);

            var verts = new Vector3[vCount];
            var normals = new Vector3[vCount];
            var uvs = new Vector2[vCount];

            for (int i = 0; i <= nLat; i++)
            {
                double lat = (-90.0 + 180.0 * i / nLat) * Math.PI / 180.0;
                double sLat = Math.Sin(lat), cLat = Math.Cos(lat);
                double n = a / Math.Sqrt(1.0 - e2 * sLat * sLat);    // prime vertical radius
                for (int j = 0; j <= nLon; j++)
                {
                    double lon = (-180.0 + 360.0 * j / nLon) * Math.PI / 180.0;
                    double sLon = Math.Sin(lon), cLon = Math.Cos(lon);

                    // ECEF point on the ellipsoid, then the (x, y, z) -> (x, z, y) swap of AxisConverter
                    double x = n * cLat * cLon, y = n * cLat * sLon, z = n * (1.0 - e2) * sLat;
                    int k = i * cols + j;
                    verts[k] = new Vector3((float)x, (float)z, (float)y);
                    normals[k] = new Vector3((float)(cLat * cLon), (float)sLat, (float)(cLat * sLon));   // geodetic "up"
                    uvs[k] = new Vector2((float)j / nLon, (float)i / nLat);
                }
            }

            // Two triangles per quad, wound so they face outwards in Unity (checked numerically).
            // The quad touching a pole has one zero-size triangle, which is skipped.
            var tris = new int[nLon * nLat * 6];
            int t = 0;
            for (int i = 0; i < nLat; i++)
            {
                for (int j = 0; j < nLon; j++)
                {
                    int va = i * cols + j;     // south-west
                    int vb = va + 1;           // south-east
                    int vc = va + cols;        // north-west
                    int vd = vc + 1;           // north-east
                    if (i != 0) { tris[t++] = va; tris[t++] = vc; tris[t++] = vb; }
                    if (i != nLat - 1) { tris[t++] = vb; tris[t++] = vc; tris[t++] = vd; }
                }
            }
            Array.Resize(ref tris, t);

            var m = new Mesh();
            m.name = "EarthWGS84_" + nLon + "x" + nLat;
            m.indexFormat = vCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            m.vertices = verts;
            m.normals = normals;
            m.uv = uvs;
            m.triangles = tris;
            m.RecalculateTangents();      // ready for a normal map later
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Where the line from the Earth's centre to the spacecraft meets the surface, as map latitude/longitude
        /// (degrees, geodetic latitude). Uses the raw simulator values, so it can be compared with any world map.
        /// </summary>
        public static void PointBelow(Vector3 posEciKm, float gmstDeg, bool ellipsoid, out double latDeg, out double lonDeg)
        {
            double g = gmstDeg * Math.PI / 180.0;
            double x = posEciKm.x * Math.Cos(g) + posEciKm.y * Math.Sin(g);      // ECI -> Earth-fixed: rotate by -GMST
            double y = -posEciKm.x * Math.Sin(g) + posEciKm.y * Math.Cos(g);
            double z = posEciKm.z;
            double geocentric = Math.Atan2(z, Math.Sqrt(x * x + y * y));
            double lat = ellipsoid ? Math.Atan(Math.Tan(geocentric) / (1.0 - E2)) : geocentric;
            latDeg = lat * 180.0 / Math.PI;
            lonDeg = Math.Atan2(y, x) * 180.0 / Math.PI;
        }
    }
}
