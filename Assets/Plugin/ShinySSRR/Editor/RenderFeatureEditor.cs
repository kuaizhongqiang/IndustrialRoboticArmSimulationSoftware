using UnityEngine;
using UnityEditor;
using UnityEngine.Rendering;

namespace ShinySSRR {

    [CustomEditor(typeof(ShinySSRR))]
    public class RenderFeatureEditor : Editor {

        SerializedProperty useDeferred, renderPassEvent;
        Volume shinyVolume;

        private void OnEnable() {
            renderPassEvent = serializedObject.FindProperty("renderPassEvent");
            useDeferred = serializedObject.FindProperty("useDeferred");

            FindShinySSRRVolume();
        }


        void FindShinySSRRVolume() {
            Volume[] vols = FindObjectsOfType<Volume>(true);
            foreach (Volume volume in vols) {
                if (volume.sharedProfile != null && volume.sharedProfile.Has<ShinyScreenSpaceRaytracedReflections>()) {
                    shinyVolume = volume;
                    return;
                }
            }
        }


        public override void OnInspectorGUI() {
            EditorGUILayout.PropertyField(renderPassEvent);
            EditorGUILayout.PropertyField(useDeferred);
            if (useDeferred.boolValue) {
                EditorGUILayout.HelpBox("Settings have moved to the Volume component. Select or create a volume object in the scene to customize Shiny SSRR settings.", MessageType.Info);
            } else {
                EditorGUILayout.HelpBox("In forward rendering, add the Reflections script to any gameobject you wish to receive reflections. Also, create a volume object to customize global Shiny SSRR settings.", MessageType.Info);
            }
            if (shinyVolume != null) {
                if (GUILayout.Button("Show Volume Settings")) {
                    Selection.SetActiveObjectWithContext(shinyVolume, null);
                    GUIUtility.ExitGUI();
                }
            }
        }

    }
}