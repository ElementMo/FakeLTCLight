#if UNITY_EDITOR
using System.Text;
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

        if (_light.UseSdfShadow)
        {
            DrawBakeBoxHandles();
            DrawBakeBoxRendererPreview();

            Handles.color = new Color(1.0f, 0.2f, 1.0f, 0.8f);
            Handles.DrawWireCube(_light.ShadowSdfBounds.center, _light.ShadowSdfBounds.size);
        }
    }

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        if (targets == null || targets.Length == 0) return;
        var anyShadow = false;
        for (var i = 0; i < targets.Length; i++)
        {
            if (((LTCAreaLight)targets[i]).UseSdfShadow)
            {
                anyShadow = true;
                break;
            }
        }
        if (!anyShadow) return;

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Shadow SDF", EditorStyles.boldLabel);

        var first = (LTCAreaLight)target;
        if (first.UseSdfShadow && first.ShadowSdf == null)
        {
            EditorGUILayout.HelpBox(
                "尚未烘焙阴影 SDF（Shadow SDF 为空）。烘焙后灯光会对遮挡物产生实时软阴影。",
                MessageType.Warning);
        }

        if (GUILayout.Button("Bake Shadow SDF"))
        {
            for (var i = 0; i < targets.Length; i++)
            {
                var l = (LTCAreaLight)targets[i];
                if (l.UseSdfShadow) LTCAreaLightSdfBaker.Bake(l);
            }
        }

        if (first.UseSdfShadow && first.ShadowSdf != null)
        {
            EditorGUILayout.ObjectField("Baked Shadow SDF", first.ShadowSdf, typeof(Texture3D), false);
            EditorGUILayout.HelpBox(
                "阴影 SDF 为无符号距离场，运行时对每个受光像素做固定步长采样（可开启自适应步数）。\n" +
                "SdfShadowSteps：每根射线的采样数；SdfShadowSoftness：软阴影系数（越大越硬）；" +
                "SdfShadowBias：自阴影偏移；SdfShadowCornerMode：阴影角采样模式（Center/TwoCorners/FourCorners，四角最柔和最贵）；" +
                "SdfShadowAdaptive：自适应步数（空旷区域大步跳过、近表面加密，最坏步数 = Steps / MinFactor）。",
                MessageType.None);
        }

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "框选模式：在 Scene 视图中拖动青色线框调整烘焙范围，绿色线框为当前命中的 Renderer。\n" +
            "建议勾选 Sdf Bake Selected Only 只烘焙选中的遮挡物；探针、地面等也可拖入 Sdf Bake Excluded。\n" +
            "遮挡物是封闭网格时可勾选 Sdf Bake Solid 烘焙为实心（内部体素视为遮挡，可避免实心物体漏光）。\n" +
            "烘焙分辨率建议 96–128；移动遮挡物后需重新烘焙。",
            MessageType.Info);

        if (GUILayout.Button("从选中对象更新烘焙框"))
        {
            var selectionBounds = GetSelectionBounds();
            if (!selectionBounds.HasValue)
            {
                EditorUtility.DisplayDialog("Update SDF Bake Box", "请先在 Hierarchy / 场景中选中需要包围的物体。", "OK");
            }
            else
            {
                for (var i = 0; i < targets.Length; i++)
                {
                    var l = (LTCAreaLight)targets[i];
                    Undo.RecordObject(l, "Update SDF Bake Box");
                    l.SdfBakeBox = selectionBounds.Value;
                    EditorUtility.SetDirty(l);
                }
            }
        }

        if (GUILayout.Button("统计框内 Renderer"))
        {
            var renderers = LTCAreaLightSdfBaker.CollectRenderersInBox(first);
            if (renderers.Count == 0)
            {
                EditorUtility.DisplayDialog("Box Renderers", "烘焙框内没有找到任何 Renderer。", "OK");
            }
            else
            {
                var sb = new StringBuilder("共 " + renderers.Count + " 个 Renderer：\n");
                var shown = Mathf.Min(renderers.Count, 20);
                for (var i = 0; i < shown; i++)
                {
                    sb.AppendLine(renderers[i].name);
                }
                if (renderers.Count > shown) sb.AppendLine("...");
                EditorUtility.DisplayDialog("Box Renderers", sb.ToString(), "OK");
            }
        }
    }

    private void DrawBakeBoxHandles()
    {
        var box = _light.SdfBakeBox;

        EditorGUI.BeginChangeCheck();
        var newCenter = Handles.PositionHandle(box.center, Quaternion.identity);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(_light, "Move SDF Bake Box");
            _light.SdfBakeBox = new Bounds(newCenter, box.size);
            EditorUtility.SetDirty(_light);
        }

        Handles.color = new Color(0.25f, 0.75f, 1.0f, 0.9f);
        Handles.DrawWireCube(box.center, box.size);

        var handleSize = HandleUtility.GetHandleSize(box.center) * 0.12f;
        DrawBakeBoxFace(new Vector3(1, 0, 0), handleSize);
        DrawBakeBoxFace(new Vector3(-1, 0, 0), handleSize);
        DrawBakeBoxFace(new Vector3(0, 1, 0), handleSize);
        DrawBakeBoxFace(new Vector3(0, -1, 0), handleSize);
        DrawBakeBoxFace(new Vector3(0, 0, 1), handleSize);
        DrawBakeBoxFace(new Vector3(0, 0, -1), handleSize);
    }

    private void DrawBakeBoxFace(Vector3 axis, float handleSize)
    {
        var box = _light.SdfBakeBox;
        var facePos = box.center + Vector3.Scale(axis, box.extents);

        EditorGUI.BeginChangeCheck();
        var newPos = Handles.Slider(facePos, axis, handleSize, Handles.CubeHandleCap, 0.0f);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(_light, "Resize SDF Bake Box");
            var delta = Vector3.Dot(newPos - box.center, axis);
            var size = box.size;
            if (Mathf.Abs(axis.x) > 0.5f) size.x = Mathf.Max(0.1f, Mathf.Abs(delta) * 2.0f);
            else if (Mathf.Abs(axis.y) > 0.5f) size.y = Mathf.Max(0.1f, Mathf.Abs(delta) * 2.0f);
            else size.z = Mathf.Max(0.1f, Mathf.Abs(delta) * 2.0f);
            _light.SdfBakeBox = new Bounds(box.center, size);
            EditorUtility.SetDirty(_light);
        }
    }

    private void DrawBakeBoxRendererPreview()
    {
        var renderers = LTCAreaLightSdfBaker.CollectRenderersInBox(_light);
        Handles.color = new Color(0.25f, 1.0f, 0.35f, 0.55f);
        for (var i = 0; i < renderers.Count; i++)
        {
            var r = renderers[i];
            if (r == null) continue;
            Handles.DrawWireCube(r.bounds.center, r.bounds.size);
        }
    }

    private static Bounds? GetSelectionBounds()
    {
        Bounds? result = null;
        var selected = Selection.gameObjects;
        for (var i = 0; i < selected.Length; i++)
        {
            var renderers = selected[i].GetComponentsInChildren<Renderer>(true);
            for (var j = 0; j < renderers.Length; j++)
            {
                var b = renderers[j].bounds;
                if (!result.HasValue)
                {
                    result = b;
                }
                else
                {
                    var current = result.Value;
                    result = new Bounds(
                        (Vector3.Min(current.min, b.min) + Vector3.Max(current.max, b.max)) * 0.5f,
                        Vector3.Max(current.max, b.max) - Vector3.Min(current.min, b.min));
                }
            }
        }
        return result;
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
