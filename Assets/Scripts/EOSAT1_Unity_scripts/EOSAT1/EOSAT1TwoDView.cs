
using System;
using System.Collections.Generic;
using UnityEngine;

namespace EOSAT1
{
    public class EOSAT1TwoDView : MonoBehaviour
    {
        [Header("Optional 2D Images")]
        [SerializeField] private Sprite earthGlobeSprite;
        [SerializeField] private Sprite spacecraftSprite;

        [Header("Angular Rate Graph")]
        [SerializeField] private float graphWindowSeconds = 120f;

        private VizController viz;

        private bool viewOpen;
        private bool graphOpen;

        private GameObject spacecraftMenuPanel;
        private bool menuWasActive;

        private readonly List<Vector2> rateSamples = new List<Vector2>();

        private long lastSequence = long.MinValue;
        private bool havePreviousAttitude;
        private Quaternion previousAttitude;
        private DateTime previousSimTime;
        private DateTime firstSimTime;

        private Texture2D fallbackEarthTexture;

        private void Awake()
        {
            viz = FindAnyObjectByType<VizController>();
            fallbackEarthTexture = CreateFallbackEarth();
        }

        private void Update()
        {
            if (viz == null)
                viz = FindAnyObjectByType<VizController>();

            if (viz == null)
                return;

            UpdateAngularRate();
        }

        // --------------------------------------------------
        // ANGULAR RATE CALCULATION
        // --------------------------------------------------

        private void UpdateAngularRate()
        {
            StateFrame frame = viz.CurrentFrame;

            if (frame == null)
                return;

            // Ignore a frame that has already been processed.
            if (frame.Seq == lastSequence)
                return;

            // A lower sequence number can indicate that replay restarted.
            if (lastSequence != long.MinValue &&
                frame.Seq < lastSequence)
            {
                ResetGraph();
            }

            lastSequence = frame.Seq;

            if (!havePreviousAttitude)
            {
                previousAttitude = frame.QBodyToEci;
                previousSimTime = frame.SimTimeUtc;
                firstSimTime = frame.SimTimeUtc;
                havePreviousAttitude = true;
                return;
            }

            double elapsedSeconds =
                (frame.SimTimeUtc - previousSimTime).TotalSeconds;

            if (elapsedSeconds <= 0)
            {
                rateSamples.Clear();
                firstSimTime = frame.SimTimeUtc;
                previousAttitude = frame.QBodyToEci;
                previousSimTime = frame.SimTimeUtc;
                return;
            }

            if (elapsedSeconds <= 10.0)
            {
                float angleDegrees = Quaternion.Angle(
                    previousAttitude,
                    frame.QBodyToEci
                );

                float angularRate =
                    angleDegrees / (float)elapsedSeconds;

                float timeSeconds =
                    (float)(frame.SimTimeUtc - firstSimTime).TotalSeconds;

                rateSamples.Add(
                    new Vector2(timeSeconds, angularRate)
                );

                // Keep the graph's history within a reasonable size.
                if (rateSamples.Count > 600)
                    rateSamples.RemoveAt(0);
            }

            previousAttitude = frame.QBodyToEci;
            previousSimTime = frame.SimTimeUtc;
        }

        private void ResetGraph()
        {
            rateSamples.Clear();
            lastSequence = long.MinValue;
            havePreviousAttitude = false;
        }

        // --------------------------------------------------
        // OPEN AND CLOSE CONTROLS
        // --------------------------------------------------

        private void OpenView()
        {
            viewOpen = true;
            viz.hideInterfaceFor2D = true;
            graphOpen = false;

            // Temporarily hide the existing world-space menu.
            spacecraftMenuPanel =
                GameObject.Find("SpacecraftMenuPanel");

            if (spacecraftMenuPanel != null)
            {
                menuWasActive = spacecraftMenuPanel.activeSelf;
                spacecraftMenuPanel.SetActive(false);
            }
        }

        private void CloseView()
        {
            viewOpen = false;
            viz.hideInterfaceFor2D = false;
            graphOpen = false;

            // Restore the existing menu exactly as it was.
            if (spacecraftMenuPanel != null && menuWasActive)
                spacecraftMenuPanel.SetActive(true);
        }

        private void OnDisable()
        {
            if (spacecraftMenuPanel != null && menuWasActive)
                spacecraftMenuPanel.SetActive(true);
        }

        // --------------------------------------------------
        // USER INTERFACE
        // --------------------------------------------------

        private void OnGUI()
        {
            if (viz == null || (!viewOpen && XrSession.DesktopOverlayHidden))
               return;

            int oldDepth = GUI.depth;
            GUI.depth = -100;

            if (!viewOpen)
            {
               if (GUI.Button(
                   new Rect(20, 100, 200, 45),
                   "Open 2D View"))
                {
                    OpenView();
            }

            GUI.depth = oldDepth;
            return;
        }

        Draw2DPanel();

         GUI.depth = oldDepth;
    }

        private void Draw2DPanel()
        {
           float screenWidth = Screen.width;
           float screenHeight = Screen.height;

           Color oldColor = GUI.color;
           GUI.color = new Color(0.015f, 0.025f, 0.055f, 0.97f);

           GUI.DrawTexture(
               new Rect(0, 0, screenWidth, screenHeight),
               Texture2D.whiteTexture
        );

        GUI.color = oldColor;

        float contentY = 35f;
        float contentHeight = screenHeight - 90f;

        float orbitWidth = graphOpen
            ? (screenWidth - 65f) * 0.58f
            : screenWidth - 55f;

        Rect orbitRect = new Rect(
             25,
             contentY,
             orbitWidth,
             contentHeight
        );

        DrawOrbitPanel(orbitRect);

        if (graphOpen)
        {
            Rect graphRect = new Rect(
             orbitRect.xMax + 15,
             contentY,
             screenWidth - orbitRect.xMax - 40,
             contentHeight
            );

            DrawGraphPanel(graphRect);
        }

       // Only two buttons in the 2D interface.

        if (GUI.Button(
            new Rect(20, screenHeight - 55, 200, 45),
            graphOpen ? "Close Angular Rate" : "Open Angular Rate"))
        {
            graphOpen = !graphOpen;
        }

        if (GUI.Button(
            new Rect(screenWidth - 195, screenHeight - 45, 170, 32),
            "Close 2D View"))
       {
            CloseView();
        }
    }

        // --------------------------------------------------
        // 2D EARTH AND ORBIT
        // --------------------------------------------------

        private void DrawOrbitPanel(Rect area)
        {
            GUI.Box(area, GUIContent.none);

            GUI.Label(
                new Rect(area.x + 15, area.y + 10, 300, 28),
                "EARTH ORBIT"
            );

            Vector2 centre = new Vector2(
                area.center.x,
                area.y + area.height * 0.47f
            );

            float radiusX = area.width * 0.37f;
            float radiusY = area.height * 0.30f;

            DrawEllipse(
                centre,
                radiusX,
                radiusY,
                new Color(0.2f, 0.65f, 0.85f),
                2f
            );

            float earthSize = Mathf.Min(
                area.width,
                area.height
            ) * 0.34f;

            Rect earthRect = new Rect(
                centre.x - earthSize / 2,
                centre.y - earthSize / 2,
                earthSize,
                earthSize
            );

            if (earthGlobeSprite != null)
            {
                GUI.DrawTexture(
                    earthRect,
                    earthGlobeSprite.texture,
                    ScaleMode.ScaleToFit,
                    true
                );
            }
            else if (fallbackEarthTexture != null)
            {
                GUI.DrawTexture(
                    earthRect,
                    fallbackEarthTexture,
                    ScaleMode.ScaleToFit,
                    true
                );
            }

            StateFrame frame = viz.CurrentFrame;

            if (frame != null)
            {
                // Use the current ECI position to place the marker
                // around the illustrative 2D orbital ellipse.
                float angle = Mathf.Atan2(
                    frame.PosEciKm.y,
                    frame.PosEciKm.x
                );

                Vector2 satellitePosition = new Vector2(
                    centre.x + radiusX * Mathf.Cos(angle),
                    centre.y + radiusY * Mathf.Sin(angle)
                );

                DrawSatellite(satellitePosition);

                GUI.Label(
                    new Rect(
                        satellitePosition.x + 12,
                        satellitePosition.y - 25,
                        120,
                        25
                    ),
                    "EOSAT-1"
                );
            }

            DrawSatelliteStatus(
                new Rect(
                    area.x + 20,
                    area.y + area.height - 105,
                    area.width - 40,
                    65
                )
            );

        }

        private void DrawSatellite(Vector2 position)
        {
            if (spacecraftSprite != null)
            {
                GUI.DrawTexture(
                    new Rect(
                        position.x - 22,
                        position.y - 22,
                        44,
                        44
                    ),
                    spacecraftSprite.texture,
                    ScaleMode.ScaleToFit,
                    true
                );

                return;
            }

            // Simple satellite icon until a spacecraft image is assigned.
            DrawRectangle(
                new Rect(
                    position.x - 8,
                    position.y - 8,
                    16,
                    16
                ),
                new Color(0.8f, 0.82f, 0.86f)
            );

            DrawRectangle(
                new Rect(
                    position.x - 27,
                    position.y - 5,
                    16,
                    10
                ),
                new Color(0.1f, 0.4f, 0.85f)
            );

            DrawRectangle(
                new Rect(
                    position.x + 11,
                    position.y - 5,
                    16,
                    10
                ),
                new Color(0.1f, 0.4f, 0.85f)
            );
        }

        private void DrawSatelliteStatus(Rect area)
        {
            GUI.Box(area, GUIContent.none);

            StateFrame frame = viz.CurrentFrame;

            if (frame == null)
            {
                GUI.Label(
                    area,
                    "Waiting for telemetry..."
                );

                return;
            }

            string status =
                "MET: " + frame.MetS.ToString("0.0") + " s"
                + "     AOCS: " + frame.AocsMode
                + "     " + (frame.InEclipse ? "ECLIPSE" : "SUNLIGHT")
                + "\n+Y Wing: " + frame.WingPy.State
                + "     -Y Wing: " + frame.WingMy.State
                + "     Antenna: " + frame.Antenna.State;

            GUI.Label(
                new Rect(
                    area.x + 10,
                    area.y + 6,
                    area.width - 20,
                    area.height - 12
                ),
                status
            );
        }

        // --------------------------------------------------
        // ANGULAR RATE GRAPH
        // --------------------------------------------------

        private void DrawGraphPanel(Rect area)
        {
            GUI.Box(area, GUIContent.none);

            GUI.Label(
                new Rect(area.x + 12, area.y + 10, area.width - 24, 28),
                "ANGULAR RATE vs TIME"
            );

            GUI.Label(
                new Rect(area.x + 12, area.y + 36, area.width - 24, 22),
                "Angular Rate (degrees/second)"
            );

            Rect plot = new Rect(
                area.x + 55,
                area.y + 75,
                area.width - 75,
                area.height - 145
            );

            if (rateSamples.Count < 2)
            {
                GUI.Label(
                    new Rect(
                        plot.x,
                        plot.center.y - 15,
                        plot.width,
                        30
                    ),
                    "Waiting for telemetry measurements..."
                );
            }
            else
            {
                DrawRatePlot(plot);
            }

            GUI.Label(
                new Rect(
                    plot.x,
                    plot.yMax + 8,
                    plot.width,
                    25
                ),
                "Time (seconds)"
            );

            if (GUI.Button(
                new Rect(
                    area.xMax - 115,
                    area.yMax - 38,
                    100,
                    27
                ),
                "Close Graph"))
            {
                graphOpen = false;
            }
        }

        private void DrawRatePlot(Rect plot)
        {
            float latestTime = rateSamples[rateSamples.Count - 1].x;
            float startTime = Mathf.Max(
                0,
                latestTime - graphWindowSeconds
            );

            float timeRange = Mathf.Max(
                1f,
                latestTime - startTime
            );

            float maxRate = 1f;

            foreach (Vector2 sample in rateSamples)
            {
                if (sample.x >= startTime)
                    maxRate = Mathf.Max(maxRate, sample.y);
            }

            maxRate *= 1.2f;

            // Horizontal grid lines and vertical labels.
            for (int i = 0; i <= 4; i++)
            {
                float fraction = i / 4f;
                float y = Mathf.Lerp(
                    plot.yMax,
                    plot.y,
                    fraction
                );

                DrawLine(
                    new Vector2(plot.x, y),
                    new Vector2(plot.xMax, y),
                    new Color(0.3f, 0.38f, 0.48f, 0.6f),
                    1f
                );

                GUI.Label(
                    new Rect(plot.x - 48, y - 10, 43, 20),
                    (maxRate * fraction).ToString("0.0")
                );
            }

            DrawLine(
                new Vector2(plot.x, plot.y),
                new Vector2(plot.x, plot.yMax),
                Color.white,
                2f
            );

            DrawLine(
                new Vector2(plot.x, plot.yMax),
                new Vector2(plot.xMax, plot.yMax),
                Color.white,
                2f
            );

            Vector2 previous = Vector2.zero;
            bool hasPrevious = false;

            foreach (Vector2 sample in rateSamples)
            {
                if (sample.x < startTime)
                    continue;

                float xFraction =
                    (sample.x - startTime) / timeRange;

                float yFraction =
                    Mathf.Clamp01(sample.y / maxRate);

                Vector2 point = new Vector2(
                    plot.x + xFraction * plot.width,
                    plot.yMax - yFraction * plot.height
                );

                if (hasPrevious)
                {
                    DrawLine(
                        previous,
                        point,
                        new Color(0.15f, 0.75f, 1f),
                        2.5f
                    );
                }

                previous = point;
                hasPrevious = true;
            }

            GUI.Label(
                new Rect(plot.x, plot.yMax + 25, plot.width, 20),
                "Latest: " + latestTime.ToString("0.0") + " s"
            );
        }

        // --------------------------------------------------
        // DRAWING HELPERS
        // --------------------------------------------------

        private void DrawEllipse(
            Vector2 centre,
            float radiusX,
            float radiusY,
            Color color,
            float thickness
        )
        {
            const int segments = 80;

            Vector2 previous = new Vector2(
                centre.x + radiusX,
                centre.y
            );

            for (int i = 1; i <= segments; i++)
            {
                float angle =
                    i * Mathf.PI * 2f / segments;

                Vector2 next = new Vector2(
                    centre.x + Mathf.Cos(angle) * radiusX,
                    centre.y + Mathf.Sin(angle) * radiusY
                );

                DrawLine(previous, next, color, thickness);
                previous = next;
            }
        }

        private void DrawLine(
            Vector2 start,
            Vector2 end,
            Color color,
            float thickness
        )
        {
            Vector2 difference = end - start;

            float length = difference.magnitude;

            if (length < 0.1f)
                return;

            float angle =
                Mathf.Atan2(difference.y, difference.x)
                * Mathf.Rad2Deg;

            Matrix4x4 oldMatrix = GUI.matrix;
            Color oldColor = GUI.color;

            GUIUtility.RotateAroundPivot(angle, start);
            GUI.color = color;

            GUI.DrawTexture(
                new Rect(
                    start.x,
                    start.y - thickness / 2f,
                    length,
                    thickness
                ),
                Texture2D.whiteTexture
            );

            GUI.matrix = oldMatrix;
            GUI.color = oldColor;
        }

        private void DrawRectangle(Rect rect, Color color)
        {
            Color oldColor = GUI.color;
            GUI.color = color;

            GUI.DrawTexture(rect, Texture2D.whiteTexture);

            GUI.color = oldColor;
        }

        // --------------------------------------------------
        // TEMPORARY EARTH PLACEHOLDER
        // --------------------------------------------------

        private Texture2D CreateFallbackEarth()
        {
            const int size = 128;

            Texture2D texture = new Texture2D(
                size,
                size,
                TextureFormat.RGBA32,
                false
            );

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - size / 2f) / (size / 2f);
                    float ny = (y - size / 2f) / (size / 2f);

                    float radius = Mathf.Sqrt(
                        nx * nx + ny * ny
                    );

                    if (radius > 1f)
                    {
                        texture.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    float land =
                        Mathf.Sin(nx * 6f + ny * 3f)
                        + Mathf.Cos(ny * 7f - nx * 2f)
                        + Mathf.Sin(nx * 9f) * Mathf.Cos(ny * 5f);

                    Color ocean = new Color(0.025f, 0.16f, 0.42f);
                    Color landColor = new Color(0.16f, 0.36f, 0.18f);

                    Color pixel = land > 0.65f
                        ? landColor
                        : ocean;

                    float lighting = 1f - radius * 0.25f;

                    pixel *= lighting;
                    pixel.a = 1f;

                    texture.SetPixel(x, y, pixel);
                }
            }

            texture.Apply();
            return texture;
        }

        private void OnDestroy()
        {
            if (fallbackEarthTexture != null)
                Destroy(fallbackEarthTexture);
        }
    }
}
