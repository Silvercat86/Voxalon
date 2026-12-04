using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(AdminChunkExporter))]
public sealed class AdminChunkExporterEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var exporter = (AdminChunkExporter)target;
        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(!Application.isPlaying || exporter.IsRunning))
        {
            if (GUILayout.Button("Export saved admin chunks")) exporter.ExportSavedChunks();
        }
        EditorGUILayout.LabelField("Progress", $"{exporter.Progress:P1}");
        if (!string.IsNullOrEmpty(exporter.LastExportPath))
        {
            EditorGUILayout.SelectableLabel(exporter.LastExportPath, EditorStyles.textField, GUILayout.Height(18));
            if (GUILayout.Button("Reveal exported package")) EditorUtility.RevealInFinder(exporter.LastExportPath);
        }
        if (!Application.isPlaying)
            EditorGUILayout.HelpBox("Enter Play Mode in the offline world. Set the base package path and chunk range before exporting.", MessageType.Info);
        if (exporter.IsRunning) Repaint();
    }
}
