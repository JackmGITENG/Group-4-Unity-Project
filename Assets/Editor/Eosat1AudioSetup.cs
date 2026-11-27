using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

namespace EOSAT1.EditorTools
{
    /// <summary>
    /// Sound set-up (27 Nov 2026).
    ///
    /// 1. Import settings for Assets/Resources/Audio (applied automatically whenever a file there is imported):
    ///      ambience_*  Streaming, Vorbis (quality 0.4), mono: read from disk while it plays, small in memory
    ///      the rest    Decompress On Load, PCM, mono: ready at once, no work when a button is pressed
    /// 2. EOSAT1 > Project > Create audio mixer: makes Assets/Resources/Audio/EOSAT1 Audio.mixer with the groups
    ///    Master > Ambience / UI / Alerts and their volumes exposed as MasterVol / AmbienceVol / UiVol / AlertsVol
    ///    (AudioManager sets them). Unity has no public scripting API for making a mixer, so this uses the Editor's
    ///    own (internal) one; if a future Unity changes it, make the mixer by hand with those names, or simply leave
    ///    it out: AudioManager then sets the same levels on its sources.
    ///    Batch: -executeMethod EOSAT1.EditorTools.Eosat1AudioSetup.CreateMixerBatch
    /// </summary>
    public class Eosat1AudioSetup : AssetPostprocessor
    {
        public const string Folder = "Assets/Resources/Audio";
        public const string MixerPath = Folder + "/EOSAT1 Audio.mixer";

        void OnPreprocessAudio()
        {
            if (!assetPath.Replace('\\', '/').StartsWith(Folder + "/")) return;
            var ai = (AudioImporter)assetImporter;
            ai.forceToMono = true;
            ai.loadInBackground = false;
            AudioImporterSampleSettings s = ai.defaultSampleSettings;
            bool ambience = Path.GetFileName(assetPath).StartsWith("ambience", StringComparison.OrdinalIgnoreCase);
            if (ambience)
            {
                s.loadType = AudioClipLoadType.Streaming;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.4f;
            }
            else
            {
                s.loadType = AudioClipLoadType.DecompressOnLoad;
                s.compressionFormat = AudioCompressionFormat.PCM;
            }
            s.preloadAudioData = true;
            ai.defaultSampleSettings = s;
        }

        [MenuItem("EOSAT1/Project/Create audio mixer")]
        public static void CreateMixerMenu()
        {
            string msg = CreateMixer();
            EditorUtility.DisplayDialog("EOSAT1 audio mixer", msg, "OK");
        }

        public static void CreateMixerBatch()
        {
            string msg = CreateMixer();
            Debug.Log("EOSAT1 audio mixer: " + msg);
            EditorApplication.Exit(msg.StartsWith("OK") ? 0 : 1);
        }

        static readonly string[] Groups = { "Ambience", "UI", "Alerts" };

        /// <summary>Makes (or re-makes) the mixer. Returns "OK ..." or the reason it could not.</summary>
        public static string CreateMixer()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                if (File.Exists(MixerPath)) AssetDatabase.DeleteAsset(MixerPath);

                Assembly ed = typeof(Editor).Assembly;
                Type ctrlType = ed.GetType("UnityEditor.Audio.AudioMixerController");
                Type groupType = ed.GetType("UnityEditor.Audio.AudioMixerGroupController");
                Type pathType = ed.GetType("UnityEditor.Audio.AudioGroupParameterPath");
                if (ctrlType == null || groupType == null) return "the Editor's mixer classes were not found in this Unity version";
                const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

                object ctrl = ctrlType.GetMethod("CreateMixerControllerAtPath", any).Invoke(null, new object[] { MixerPath });
                object master = ctrlType.GetProperty("masterGroup", any).GetValue(ctrl);
                MethodInfo createGroup = ctrlType.GetMethod("CreateNewGroup", any);
                MethodInfo addChild = ctrlType.GetMethod("AddChildToParent", any);
                var all = new List<KeyValuePair<string, object>> { new KeyValuePair<string, object>("Master", master) };
                foreach (string name in Groups)
                {
                    object g = createGroup.Invoke(ctrl, new object[] { name, false });
                    addChild.Invoke(ctrl, new object[] { g, master });
                    all.Add(new KeyValuePair<string, object>(name, g));
                }

                // expose each group's volume under a fixed name
                int exposed = 0;
                MethodInfo guidForVolume = groupType.GetMethod("GetGUIDForVolume", any);
                MethodInfo addExposed = ctrlType.GetMethod("AddExposedParameter", any);
                PropertyInfo exposedProp = ctrlType.GetProperty("exposedParameters", any);
                if (guidForVolume != null && addExposed != null && pathType != null && exposedProp != null)
                {
                    foreach (var kv in all)
                    {
                        object guid = guidForVolume.Invoke(kv.Value, null);
                        object path = Activator.CreateInstance(pathType, kv.Value, guid);
                        addExposed.Invoke(ctrl, new object[] { path });
                        exposed++;
                    }
                    // rename them (they are added as "MyExposedParam ...")
                    Array arr = (Array)exposedProp.GetValue(ctrl);
                    for (int i = 0; i < arr.Length; i++)
                    {
                        object p = arr.GetValue(i);
                        Type pt = p.GetType();
                        object guid = pt.GetField("guid", any).GetValue(p);
                        foreach (var kv in all)
                            if (guid.Equals(guidForVolume.Invoke(kv.Value, null)))
                            {
                                string n = kv.Key == "Master" ? "MasterVol" : kv.Key == "UI" ? "UiVol" : kv.Key + "Vol";
                                pt.GetField("name", any).SetValue(p, n);
                                arr.SetValue(p, i);
                            }
                    }
                    exposedProp.SetValue(ctrl, arr);
                }
                EditorUtility.SetDirty((UnityEngine.Object)ctrl);
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(MixerPath);

                // check what came out
                var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
                if (mixer == null) return "the mixer file was not written";
                int groups = mixer.FindMatchingGroups("").Length;
                float v;
                bool vols = mixer.GetFloat("MasterVol", out v) && mixer.GetFloat("AmbienceVol", out v) && mixer.GetFloat("UiVol", out v) && mixer.GetFloat("AlertsVol", out v);
                return "OK: " + MixerPath + " with " + groups + " groups (Master, Ambience, UI, Alerts), volumes exposed: " + (vols ? "yes" : "NO (" + exposed + " added)");
            }
            catch (Exception e)
            {
                Exception inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                return "could not make the mixer: " + inner.GetType().Name + ": " + inner.Message;
            }
        }
    }
}
