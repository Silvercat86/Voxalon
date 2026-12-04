using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(WorldPregenerator))]
public sealed class WorldPregeneratorEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var pregenerator = (WorldPregenerator)target;

        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(!Application.isPlaying || pregenerator.IsRunning))
        {
            if (GUILayout.Button("Pregenerate and export world"))
                pregenerator.StartPregeneration();
        }
        using (new EditorGUI.DisabledScope(!Application.isPlaying || !pregenerator.IsRunning))
        {
            if (GUILayout.Button("Cancel pregeneration"))
                pregenerator.CancelPregeneration();
        }

        EditorGUILayout.LabelField("Progress", $"{pregenerator.Progress:P1}");
        if (!string.IsNullOrEmpty(pregenerator.LastExportPath))
        {
            EditorGUILayout.SelectableLabel(pregenerator.LastExportPath, EditorStyles.textField, GUILayout.Height(18));
            if (GUILayout.Button("Reveal exported package"))
                EditorUtility.RevealInFinder(pregenerator.LastExportPath);
        }

        if (!Application.isPlaying)
            EditorGUILayout.HelpBox("Enter Play Mode and select the World object to run data-only pregeneration.", MessageType.Info);
        if (pregenerator.IsRunning)
            Repaint();
    }
}
