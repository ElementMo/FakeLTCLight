#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using LTCLight;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Bakes a signed-distance volume for a container interior.
///
/// The bake grid is the world AABB of the Interior Mesh. Voxels on the mesh
/// surface become walls; the connected empty region containing the light's
/// position is "inside" (the grid faces act as virtual caps, so the opening
/// plane of the container should be flush with one face of the AABB).
/// The result is a signed distance field (negative inside) stored as an
/// RGBAHalf Texture3D, sampled with trilinear filtering at runtime.
/// </summary>
public static class LTCAreaLightSdfBaker
{
    public static bool Bake(LTCAreaLight light)
    {
        var meshFilter = light.InteriorMesh;
        if (meshFilter == null || meshFilter.sharedMesh == null)
        {
            EditorUtility.DisplayDialog("Bake Container SDF", "请先在 Interior Mesh 字段指定容器内壁的 MeshFilter。", "OK");
            return false;
        }

        var mesh = meshFilter.sharedMesh;
        var triangles = mesh.triangles;
        if (mesh.vertexCount == 0 || triangles.Length < 3)
        {
            EditorUtility.DisplayDialog("Bake Container SDF", "Interior Mesh 没有可用三角形。", "OK");
            return false;
        }

            var baseBounds = GeometryUtility.CalculateBounds(mesh.vertices, meshFilter.transform.localToWorldMatrix);
            if (baseBounds.size.x <= 0.0f || baseBounds.size.y <= 0.0f || baseBounds.size.z <= 0.0f)
            {
                EditorUtility.DisplayDialog("Bake Container SDF", "Interior Mesh 包围盒无效。", "OK");
                return false;
            }

            var res = ClampResolution(light.SdfResolution);
            var nx = res.x;
            var ny = res.y;
            var nz = res.z;
            var baseCell = new Vector3(baseBounds.size.x / nx, baseBounds.size.y / ny, baseBounds.size.z / nz);

            // Expand the grid on all sides so axis-aligned container surfaces
            // (floor, walls) no longer sit exactly on a grid face - otherwise
            // the shader's hard uv-bound rejection flickers on those surfaces.
            // The opening side gains a matching amount of natural light spill.
            var padding = Mathf.Max(baseCell.x, Mathf.Max(baseCell.y, baseCell.z)) * Mathf.Max(0, light.SdfGridPadding);
            var bounds = new Bounds(baseBounds.center, baseBounds.size + Vector3.one * (padding * 2.0f));

            var cell = new Vector3(bounds.size.x / nx, bounds.size.y / ny, bounds.size.z / nz);
            var maxDist = bounds.size.magnitude;
        var wallThreshold = Mathf.Max(cell.x, Mathf.Max(cell.y, cell.z)) * 0.5f;
        var voxelCount = nx * ny * nz;

        // World-space triangles + per-triangle AABBs.
        var mtx = meshFilter.transform.localToWorldMatrix;
        var verts = mesh.vertices;
        var triCount = triangles.Length / 3;
        var triA = new Vector3[triCount];
        var triB = new Vector3[triCount];
        var triC = new Vector3[triCount];
        var triMin = new Vector3[triCount];
        var triMax = new Vector3[triCount];
        for (var t = 0; t < triCount; t++)
        {
            triA[t] = mtx.MultiplyPoint3x4(verts[triangles[t * 3]]);
            triB[t] = mtx.MultiplyPoint3x4(verts[triangles[t * 3 + 1]]);
            triC[t] = mtx.MultiplyPoint3x4(verts[triangles[t * 3 + 2]]);
            triMin[t] = Vector3.Min(triA[t], Vector3.Min(triB[t], triC[t])) - Vector3.one * wallThreshold;
            triMax[t] = Vector3.Max(triA[t], Vector3.Max(triB[t], triC[t])) + Vector3.one * wallThreshold;
        }

        // Distance pass.
        var dist = new float[voxelCount];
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
                EditorUtility.DisplayProgressBar("Bake Container SDF", "Distance pass " + v + " / " + voxelCount, (float)v / voxelCount);
            }
        }

        try
        {
            // Wall mask.
            var wall = new bool[voxelCount];
            for (var v = 0; v < voxelCount; v++) wall[v] = dist[v] <= wallThreshold;

            // Flood fill "inside" from the light position; grid faces act as virtual caps.
            var inside = new bool[voxelCount];
            var lightPos = light.transform.position;
            if (lightPos.x < bounds.min.x || lightPos.x > bounds.max.x ||
                lightPos.y < bounds.min.y || lightPos.y > bounds.max.y ||
                lightPos.z < bounds.min.z || lightPos.z > bounds.max.z)
            {
                EditorUtility.DisplayDialog(
                    "Bake Container SDF",
                    "灯光位置不在 Interior Mesh 的包围盒内，无法确定容器内部区域。",
                    "OK");
                return false;
            }

            var ox = Mathf.Clamp(Mathf.FloorToInt((lightPos.x - bounds.min.x) / cell.x), 0, nx - 1);
            var oy = Mathf.Clamp(Mathf.FloorToInt((lightPos.y - bounds.min.y) / cell.y), 0, ny - 1);
            var oz = Mathf.Clamp(Mathf.FloorToInt((lightPos.z - bounds.min.z) / cell.z), 0, nz - 1);
            var origin = ox + oy * nx + oz * nx * ny;
            if (wall[origin])
            {
                EditorUtility.DisplayDialog(
                    "Bake Container SDF",
                    "灯光位置落在了内壁体素内（或容器体积太小/分辨率太低）。请确认灯光在容器内部后重试。",
                    "OK");
                return false;
            }

            var stack = new Stack<int>();
            stack.Push(origin);
            inside[origin] = true;
            while (stack.Count > 0)
            {
                var idx = stack.Pop();
                var x = idx % nx;
                var yz = idx / nx;
                var y = yz % ny;
                var z = yz / ny;
                TryFlood(stack, inside, wall, nx, ny, nz, x - 1, y, z);
                TryFlood(stack, inside, wall, nx, ny, nz, x + 1, y, z);
                TryFlood(stack, inside, wall, nx, ny, nz, x, y - 1, z);
                TryFlood(stack, inside, wall, nx, ny, nz, x, y + 1, z);
                TryFlood(stack, inside, wall, nx, ny, nz, x, y, z - 1);
                TryFlood(stack, inside, wall, nx, ny, nz, x, y, z + 1);
            }

            // Wall voxels adjacent to the flooded interior belong to the inner
            // surface (lit); the remaining wall voxels stay outside (dark).
            for (var v = 0; v < voxelCount; v++)
            {
                if (!wall[v] || inside[v]) continue;
                var x = v % nx;
                var yz = v / nx;
                var y = yz % ny;
                var z = yz / ny;
                if (HasInsideNeighbor(inside, nx, ny, nz, x, y, z))
                {
                    inside[v] = true;
                }
            }

            // Plain signed distance: negative inside, positive outside.
            // Alignment / soft edge are handled at runtime by
            // SdfBoundaryOffset / SdfSoftEdge, so no bake-time offset here.
            var colors = new Color[voxelCount];
            for (var v = 0; v < voxelCount; v++)
            {
                var d = Mathf.Min(dist[v], maxDist);
                var s = inside[v] ? -d : d;
                colors[v] = new Color(s, 0.0f, 0.0f, 1.0f);
            }

            var tex = new Texture3D(nx, ny, nz, TextureFormat.RGBAHalf, false);
            tex.name = "SDF_" + mesh.name;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.SetPixels(colors);
            tex.Apply(false);

            const string folder = "Assets/LTCLight/SDF";
            if (!AssetDatabase.IsValidFolder(folder))
            {
                AssetDatabase.CreateFolder("Assets/LTCLight", "SDF");
            }

            var path = folder + "/" + Sanitize(mesh.name + "_" + light.gameObject.name) + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Texture3D>(path);
            if (existing != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(tex, path);
            AssetDatabase.SaveAssets();

            light.ContainerSdf = tex;
            light.SdfBounds = bounds;
            EditorUtility.SetDirty(light);
            return true;
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    private static void TryFlood(
        Stack<int> stack,
        bool[] inside,
        bool[] wall,
        int nx,
        int ny,
        int nz,
        int x,
        int y,
        int z)
    {
        if (x < 0 || x >= nx || y < 0 || y >= ny || z < 0 || z >= nz) return;
        var idx = x + y * nx + z * nx * ny;
        if (inside[idx] || wall[idx]) return;
        inside[idx] = true;
        stack.Push(idx);
    }

    private static bool HasInsideNeighbor(bool[] inside, int nx, int ny, int nz, int x, int y, int z)
    {
        return (x > 0 && inside[(x - 1) + y * nx + z * nx * ny])
            || (x + 1 < nx && inside[(x + 1) + y * nx + z * nx * ny])
            || (y > 0 && inside[x + (y - 1) * nx + z * nx * ny])
            || (y + 1 < ny && inside[x + (y + 1) * nx + z * nx * ny])
            || (z > 0 && inside[x + y * nx + (z - 1) * nx * ny])
            || (z + 1 < nz && inside[x + y * nx + (z + 1) * nx * ny]);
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
