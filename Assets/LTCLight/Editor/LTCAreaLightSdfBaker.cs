#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using LTCLight;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Bakes an unsigned distance field (distance to the nearest occluder surface)
/// inside a manually placed box. The runtime shader uses it for real-time soft
/// shadows by uniform fixed-step sampling from each lit surface toward the
/// area light.
/// </summary>
public static class LTCAreaLightSdfBaker
{
    private const string VolumeCubeName = "LTCAreaLightVolume";
    private const string SdfFolder = "Assets/LTCLight/SDF";

    public static bool Bake(LTCAreaLight light)
    {
        if (!TryCollectTriangles(light, out var triA, out var triB, out var triC, out var baseBounds, out var error))
        {
            EditorUtility.DisplayDialog("Bake Shadow SDF", error, "OK");
            return false;
        }
        return BakeCore(light, triA, triB, triC, baseBounds);
    }

    /// <summary>
    /// All Renderers that would participate in a bake right now. Shared with
    /// the editor so the scene view / inspector can preview the result.
    /// </summary>
    public static List<Renderer> CollectRenderersInBox(LTCAreaLight light)
    {
        var result = new List<Renderer>();
        var box = light.SdfBakeBox;
        var all = light.SdfBakeSelectedOnly ? CollectSelectedRenderers() : Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude);
        for (var i = 0; i < all.Length; i++)
        {
            var r = all[i];
            if (r == null || !r.enabled) continue;
            if (r == light._volumeRenderer || r.name == VolumeCubeName) continue;
            if (light.SdfBakeExcluded != null && light.SdfBakeExcluded.Contains(r.gameObject)) continue;
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
            if (!IsIncluded(r.bounds, box, light.SdfBakeIncludeIntersecting)) continue;
            result.Add(r);
        }
        return result;
    }

    private static Renderer[] CollectSelectedRenderers()
    {
        var list = new List<Renderer>();
        var selected = Selection.gameObjects;
        for (var i = 0; i < selected.Length; i++)
        {
            if (selected[i] == null) continue;
            list.AddRange(selected[i].GetComponentsInChildren<Renderer>(true));
        }
        return list.ToArray();
    }

    private static bool TryCollectTriangles(
        LTCAreaLight light,
        out List<Vector3> triA,
        out List<Vector3> triB,
        out List<Vector3> triC,
        out Bounds baseBounds,
        out string error)
    {
        triA = new List<Vector3>();
        triB = new List<Vector3>();
        triC = new List<Vector3>();

        var box = light.SdfBakeBox;
        if (box.size.x <= 0.0f || box.size.y <= 0.0f || box.size.z <= 0.0f)
        {
            baseBounds = default;
            error = "烘焙框（SDF Bake Box）尺寸无效，请在 Scene 视图中调整烘焙框范围。";
            return false;
        }

        var renderers = CollectRenderersInBox(light);
        if (renderers.Count == 0)
        {
            baseBounds = default;
            error = "烘焙框内没有找到任何 MeshRenderer / SkinnedMeshRenderer。\n请调整烘焙框范围、选中需要烘焙的物体，或确认目标物体已启用且带有有效网格。";
            return false;
        }

        var names = new StringBuilder();
        for (var i = 0; i < renderers.Count; i++)
        {
            if (i > 0) names.Append("、");
            names.Append(renderers[i].name);
        }
        Debug.Log("[LTCLight] SDF 阴影烘焙收集到 " + renderers.Count + " 个 Renderer：" + names, light);

        for (var i = 0; i < renderers.Count; i++)
        {
            var r = renderers[i];
            if (r is MeshRenderer)
            {
                if (r.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh != null)
                {
                    AppendMeshTriangles(filter.sharedMesh, r.transform.localToWorldMatrix, triA, triB, triC);
                }
            }
            else if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
            {
                // SkinnedMesh 使用绑定姿势（bind pose）的网格参与烘焙，
                // 动画变形不会反映在 SDF 中。
                AppendMeshTriangles(smr.sharedMesh, r.transform.localToWorldMatrix, triA, triB, triC);
            }
        }

        if (triA.Count == 0)
        {
            baseBounds = default;
            error = "框内 Renderer 均没有可用网格（Mesh）。";
            return false;
        }

        baseBounds = box;
        error = null;
        return true;
    }

    private static void AppendMeshTriangles(
        Mesh mesh,
        Matrix4x4 mtx,
        List<Vector3> triA,
        List<Vector3> triB,
        List<Vector3> triC)
    {
        var triangles = mesh.triangles;
        var verts = mesh.vertices;
        if (verts == null || triangles == null || triangles.Length < 3) return;

        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            triA.Add(mtx.MultiplyPoint3x4(verts[triangles[t]]));
            triB.Add(mtx.MultiplyPoint3x4(verts[triangles[t + 1]]));
            triC.Add(mtx.MultiplyPoint3x4(verts[triangles[t + 2]]));
        }
    }

    private static bool IsIncluded(Bounds rendererBounds, Bounds box, bool intersecting)
    {
        if (intersecting) return rendererBounds.Intersects(box);
        return box.Contains(rendererBounds.min) && box.Contains(rendererBounds.max);
    }

    private static bool BuildDistanceField(
        LTCAreaLight light,
        List<Vector3> triA,
        List<Vector3> triB,
        List<Vector3> triC,
        Bounds baseBounds,
        out float[] dist,
        out Bounds bounds,
        out int nx,
        out int ny,
        out int nz,
        out float maxDist,
        out float wallThreshold,
        out Vector3[] triMin,
        out Vector3[] triMax)
    {
        dist = null;
        bounds = default;
        nx = ny = nz = 0;
        maxDist = 0.0f;
        wallThreshold = 0.0f;
        triMin = null;
        triMax = null;

        if (baseBounds.size.x <= 0.0f || baseBounds.size.y <= 0.0f || baseBounds.size.z <= 0.0f)
        {
            EditorUtility.DisplayDialog("Bake Shadow SDF", "包围盒无效。", "OK");
            return false;
        }

        var res = ClampResolution(light.SdfResolution);
        nx = res.x;
        ny = res.y;
        nz = res.z;
        var baseCell = new Vector3(baseBounds.size.x / nx, baseBounds.size.y / ny, baseBounds.size.z / nz);

        // Expand the grid on all sides so axis-aligned surfaces no longer sit
        // exactly on a grid face - otherwise the shader's hard uv-bound
        // rejection flickers on those surfaces.
        var padding = Mathf.Max(baseCell.x, Mathf.Max(baseCell.y, baseCell.z)) * Mathf.Max(0, light.SdfGridPadding);
        bounds = new Bounds(baseBounds.center, baseBounds.size + Vector3.one * (padding * 2.0f));

        var cell = new Vector3(bounds.size.x / nx, bounds.size.y / ny, bounds.size.z / nz);
        maxDist = bounds.size.magnitude;
        wallThreshold = Mathf.Max(cell.x, Mathf.Max(cell.y, cell.z)) * 0.5f;
        var voxelCount = nx * ny * nz;

        // World-space triangles + per-triangle AABBs.
        var triCount = triA.Count;
        triMin = new Vector3[triCount];
        triMax = new Vector3[triCount];
        for (var t = 0; t < triCount; t++)
        {
            triMin[t] = Vector3.Min(triA[t], Vector3.Min(triB[t], triC[t])) - Vector3.one * wallThreshold;
            triMax[t] = Vector3.Max(triA[t], Vector3.Max(triB[t], triC[t])) + Vector3.one * wallThreshold;
        }

        // Distance pass.
        dist = new float[voxelCount];
        for (var v = 0; v < voxelCount; v++)
        {
            var x = v % nx;
            var yz = v / nx;
            var y = yz % ny;
            var z = yz / ny;
            var p = new Vector3(
                bounds.min.x + cell.x * (x + 0.5f),
                bounds.min.y + cell.y * (y + 0.5f),
                bounds.min.z + cell.z * (z + 0.5f));

            // Only test triangles whose (expanded) AABB overlaps the voxel cell.
            var vMin = p - cell * 0.5f - Vector3.one * wallThreshold;
            var vMax = p + cell * 0.5f + Vector3.one * wallThreshold;
            var best = maxDist;
            for (var t = 0; t < triCount; t++)
            {
                if (triMax[t].x < vMin.x || triMin[t].x > vMax.x) continue;
                if (triMax[t].y < vMin.y || triMin[t].y > vMax.y) continue;
                if (triMax[t].z < vMin.z || triMin[t].z > vMax.z) continue;

                var d = DistPointTriangle(p, triA[t], triB[t], triC[t]);
                if (d < best) best = d;
            }
            dist[v] = best;

            if ((v & 4095) == 0)
            {
                EditorUtility.DisplayProgressBar("Bake Shadow SDF", "Distance pass " + v + " / " + voxelCount, (float)v / voxelCount);
            }
        }
        return true;
    }

    private static bool BakeCore(
        LTCAreaLight light,
        List<Vector3> triA,
        List<Vector3> triB,
        List<Vector3> triC,
        Bounds baseBounds)
    {
        try
        {
            if (!BuildDistanceField(
                    light, triA, triB, triC, baseBounds,
                    out var dist, out var bounds, out var nx, out var ny, out var nz,
                    out var maxDist, out var wallThreshold, out var triMin, out var triMax))
            {
                return false;
            }

            var voxelCount = nx * ny * nz;
            bool[] inside = null;
            if (light.SdfBakeSolid)
            {
                inside = ComputeInsideMask(
                    nx, ny, nz, bounds, triA, triB, triC, triMin, triMax);
            }

            // Signed distance: negative inside solid occluders (if SdfBakeSolid
            // is on), positive everywhere else. The runtime shader treats
            // near-zero / negative samples as full occlusion.
            // Single-channel half float: the shader only samples .r, so RHalf
            // (2 bytes/voxel) keeps trilinear fetches cache-friendly instead
            // of RGBAHalf (8 bytes/voxel). SetPixelData expects raw data in
            // the texture's exact byte layout, so each value must be encoded
            // to its 16-bit half bit pattern (float[] would be 4 bytes per
            // element and scramble the texels).
            var values = new ushort[voxelCount];
            for (var v = 0; v < voxelCount; v++)
            {
                var d = Mathf.Min(dist[v], maxDist);
                values[v] = Mathf.FloatToHalf(inside != null && inside[v] ? -d : d);
            }

            var res = ClampResolution(light.SdfResolution);
            var tex = new Texture3D(res.x, res.y, res.z, TextureFormat.RHalf, false);
            tex.name = "ShadowSDF_" + light.gameObject.name;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.SetPixelData(values, 0);
            tex.Apply(false);

            if (!AssetDatabase.IsValidFolder(SdfFolder))
            {
                AssetDatabase.CreateFolder("Assets/LTCLight", "SDF");
            }

            var path = SdfFolder + "/" + Sanitize("ShadowSDF_" + light.gameObject.name) + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Texture3D>(path);
            if (existing != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(tex, path);
            AssetDatabase.SaveAssets();

            light.ShadowSdf = tex;
            light.ShadowSdfBounds = bounds;
            EditorUtility.SetDirty(light);
            return true;
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    /// <summary>
    /// Even-odd ray casting along +X from every voxel center to determine
    /// which voxels lie inside closed (watertight) meshes.
    /// </summary>
    private static bool[] ComputeInsideMask(
        int nx,
        int ny,
        int nz,
        Bounds bounds,
        List<Vector3> triA,
        List<Vector3> triB,
        List<Vector3> triC,
        Vector3[] triMin,
        Vector3[] triMax)
    {
        var cell = new Vector3(bounds.size.x / nx, bounds.size.y / ny, bounds.size.z / nz);
        var inside = new bool[nx * ny * nz];

        for (var v = 0; v < inside.Length; v++)
        {
            var x = v % nx;
            var yz = v / nx;
            var y = yz % ny;
            var z = yz / ny;
            var p = new Vector3(
                bounds.min.x + cell.x * (x + 0.5f),
                bounds.min.y + cell.y * (y + 0.5f),
                bounds.min.z + cell.z * (z + 0.5f));

            // Deterministic sub-cell jitter so rays do not pass exactly
            // through triangle vertices/edges (which breaks parity).
            var h = (uint)(v * 2654435761u);
            var jitter = new Vector3(
                (((h & 255) / 255.0f) - 0.5f) * cell.x * 0.25f,
                ((((h >> 8) & 255) / 255.0f) - 0.5f) * cell.y * 0.25f,
                ((((h >> 16) & 255) / 255.0f) - 0.5f) * cell.z * 0.25f);
            var origin = p + jitter;

            var hits = 0;
            for (var t = 0; t < triA.Count; t++)
            {
                // A +X ray can only hit triangles spanning origin.y/z whose
                // x-range reaches the origin.
                if (triMax[t].x < origin.x) continue;
                if (triMin[t].y > origin.y || triMax[t].y < origin.y) continue;
                if (triMin[t].z > origin.z || triMax[t].z < origin.z) continue;
                if (RayIntersectsTriangle(origin, Vector3.right, triA[t], triB[t], triC[t])) hits++;
            }
            inside[v] = (hits & 1) == 1;

            if ((v & 16383) == 0)
            {
                EditorUtility.DisplayProgressBar(
                    "Bake Shadow SDF", "Inside pass " + v + " / " + inside.Length, (float)v / inside.Length);
            }
        }
        return inside;
    }

    // Moller-Trumbore ray/triangle intersection.
    private static bool RayIntersectsTriangle(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b, Vector3 c)
    {
        var edge1 = b - a;
        var edge2 = c - a;
        var pvec = Vector3.Cross(dir, edge2);
        var det = Vector3.Dot(edge1, pvec);
        if (Mathf.Abs(det) < 1e-12f) return false;

        var invDet = 1.0f / det;
        var tvec = origin - a;
        var u = Vector3.Dot(tvec, pvec) * invDet;
        if (u < 0.0f || u > 1.0f) return false;

        var qvec = Vector3.Cross(tvec, edge1);
        var v = Vector3.Dot(dir, qvec) * invDet;
        if (v < 0.0f || u + v > 1.0f) return false;

        var t = Vector3.Dot(edge2, qvec) * invDet;
        return t > 1e-6f;
    }

    private static Vector3Int ClampResolution(Vector3Int r)
    {
        return new Vector3Int(
            Mathf.Clamp(r.x, 8, 128),
            Mathf.Clamp(r.y, 8, 128),
            Mathf.Clamp(r.z, 8, 128));
    }

    private static string Sanitize(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(char.IsLetterOrDigit(c) ? c : '_');
        }
        return sb.ToString();
    }

    // Ericson, "Real-Time Collision Detection" - closest point on triangle.
    private static float DistPointTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a;
        var ac = c - a;
        var ap = p - a;
        var d1 = Vector3.Dot(ab, ap);
        var d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0.0f && d2 <= 0.0f) return (p - a).magnitude;

        var bp = p - b;
        var d3 = Vector3.Dot(ab, bp);
        var d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0.0f && d4 <= d3) return (p - b).magnitude;

        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0.0f && d1 >= 0.0f && d3 <= 0.0f)
        {
            var v = d1 / (d1 - d3);
            return (p - (a + ab * v)).magnitude;
        }

        var cp = p - c;
        var d5 = Vector3.Dot(ab, cp);
        var d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0.0f && d5 <= d6) return (p - c).magnitude;

        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0.0f && d2 >= 0.0f && d6 <= 0.0f)
        {
            var w = d2 / (d2 - d6);
            return (p - (a + ac * w)).magnitude;
        }

        var va = d3 * d6 - d5 * d4;
        if (va <= 0.0f && (d4 - d3) >= 0.0f && (d5 - d6) >= 0.0f)
        {
            var w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            return (p - (b + (c - b) * w)).magnitude;
        }

        var denom = 1.0f / (va + vb + vc);
        var vv = vb * denom;
        var ww = vc * denom;
        return (p - (a + ab * vv + ac * ww)).magnitude;
    }
}
#endif
