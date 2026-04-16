#if UNITY_EDITOR
using LTCLight;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(LTCAreaLight))]
[CanEditMultipleObjects]
public sealed class LTCAreaLightEditor : Editor
{
    private LTCAreaLight _light;

    private void OnEnable()
    {
        _light = (LTCAreaLight)target;
    }

    private void OnSceneGUI()
    {
        if (_light == null) return;

        _light.GetLightGeometry(out var center, out _, out _, out var normal, out var v0, out var v1, out var v2, out var v3);

        Handles.color = Color.Lerp(_light.Color, Color.white, 0.2f);
        Handles.DrawAAPolyLine(3.0f, v0, v1, v3, v2, v0);
        Handles.DrawLine(center, center + normal * GetNormalLength());

        DrawSizeHandle(Vector3.right, "Change Area Light Width", value =>
        {
            _light.Size = new Vector2(value, _light.Size.y);
        });

        DrawSizeHandle(Vector3.up, "Change Area Light Height", value =>
        {
            _light.Size = new Vector2(_light.Size.x, value);
        });

        EditorGUI.BeginChangeCheck();
        var newRange = Handles.RadiusHandle(Quaternion.identity, center, _light.Range);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(_light, "Change Area Light Range");
            _light.Range = Mathf.Max(0.01f, newRange);
            EditorUtility.SetDirty(_light);
        }
    }

    private void DrawSizeHandle(Vector3 localAxis, string undoName, System.Action<float> applyValue)
    {
        var axis = _light.transform.TransformDirection(localAxis).normalized;
        var center = _light.transform.position;
        var size = localAxis == Vector3.right ? _light.Size.x : _light.Size.y;
        var halfSize = size * 0.5f;

        DrawSizeHandleSide(center, axis, halfSize, undoName, applyValue);
        DrawSizeHandleSide(center, -axis, halfSize, undoName, applyValue);
    }

    private void DrawSizeHandleSide(Vector3 center, Vector3 axis, float halfSize, string undoName, System.Action<float> applyValue)
    {
        var handlePosition = center + axis * halfSize;
        var handleSize = HandleUtility.GetHandleSize(handlePosition) * 0.08f;

        EditorGUI.BeginChangeCheck();
        var newPosition = Handles.Slider(handlePosition, axis, handleSize, Handles.CubeHandleCap, 0.0f);
        if (EditorGUI.EndChangeCheck())
        {
            var newHalfSize = Mathf.Max(0.0f, Vector3.Dot(newPosition - center, axis));
            Undo.RecordObject(_light, undoName);
            applyValue(newHalfSize * 2.0f);
            EditorUtility.SetDirty(_light);
        }
    }

    private float GetNormalLength()
    {
        return Mathf.Max(0.25f, Mathf.Min(_light.Range, Mathf.Max(_light.Size.x, _light.Size.y) * 0.5f));
    }
}
#endif