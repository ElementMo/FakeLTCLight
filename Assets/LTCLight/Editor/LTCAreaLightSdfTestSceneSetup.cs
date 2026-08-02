#if UNITY_EDITOR
using System.Collections.Generic;
using LTCLight;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One-click test scene: an open-top cylinder pot (non-box interior) with an
/// SDF-baked area light. Red probe = inside (lit), blue/green probes = outside
/// the pot wall (must stay dark) - the corner probe proves the SDF rejects
/// regions an AABB containment would wrongly light.
/// </summary>
public static class LTCAreaLightSdfTestSceneSetup
{
    [MenuItem("LTCLight/Setup SDF Container Test Scene")]
    public static void Setup()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        scene.name = "SDFContainerTest";

        var plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
        plane.name = "Ground";
        plane.transform.position = new Vector3(0, -0.62f, 0);
        plane.transform.localScale = new Vector3(5, 1, 5);
        plane.GetComponent<MeshRenderer>().sharedMaterial = CreateStandardMaterial(0.75f);

        // Open-top cylinder pot, radius 0.8, height 1.2 (y in [-0.6, 0.6]).
        var pot = new GameObject("Pot (Open Cylinder)");
        var filter = pot.AddComponent<MeshFilter>();
        filter.sharedMesh = CreateOpenCylinderMesh(0.8f, 1.2f, 20);
        var potRenderer = pot.AddComponent<MeshRenderer>();
        potRenderer.sharedMaterial = CreateStandardMaterial(0.9f);

        CreateProbe("Probe Inside", new Vector3(0, -0.1f, 0), 0.14f, new Color(0.9f, 0.15f, 0.15f));
        CreateProbe("Probe Corner (outside wall, inside AABB)", new Vector3(0.62f, -0.2f, 0.62f), 0.16f, new Color(0.1f, 0.5f, 0.9f));
        CreateProbe("Probe Side (outside grid)", new Vector3(0.95f, 0.05f, 0), 0.16f, new Color(0.1f, 0.8f, 0.4f));

        var lightGo = new GameObject("Area Light (Pot)");
        var light = lightGo.AddComponent<LTCAreaLight>();
        light.Size = new Vector2(0.7f, 0.7f);
        light.Range = 10.0f;
        light.Color = Color.white;
        light.Intensity = 8.0f;
        light.Diffuse = true;
        light.Specular = true;
        lightGo.transform.position = new Vector3(0, 0.15f, 0);
        lightGo.transform.rotation = Quaternion.Euler(90, 0, 0); // forward = down
        light.InteriorMesh = filter;
        light.SdfResolution = new Vector3Int(32, 32, 32);
        light.SdfBoundaryOffset = 0.02f;
        light.SdfSoftEdge = 0.03f;
        light.UseContainerSdf = true;

        if (!LTCAreaLightSdfBaker.Bake(light))
        {
            Debug.LogError("SDF bake failed, scene setup aborted.");
            return;
        }

        var dirGo = new GameObject("Directional Light");
        var dir = dirGo.AddComponent<Light>();
        dir.type = LightType.Directional;
        dir.intensity = 0.6f;
        dirGo.transform.rotation = Quaternion.Euler(50, -30, 0);

        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.transform.position = new Vector3(2.4f, 1.1f, 2.4f);
        cam.transform.LookAt(new Vector3(0, 0.15f, 0));

        EditorUtility.SetDirty(light);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, "Assets/Scenes/SDFContainerTest.unity");
        Selection.activeGameObject = lightGo;
        SceneView.RepaintAll();

        Debug.Log("SDF container test scene created: Assets/Scenes/SDFContainerTest.unity");
    }

    private static Material CreateStandardMaterial(float gray)
    {
        var material = new Material(Shader.Find("Standard"));
        material.color = new Color(gray, gray, gray, 1.0f);
        return material;
    }

    private static void CreateProbe(string name, Vector3 position, float radius, Color color)
    {
        var probe = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        probe.name = name;
        probe.transform.position = position;
        probe.transform.localScale = Vector3.one * (radius * 2.0f);
        var material = CreateStandardMaterial(0.8f);
        material.color = color;
        probe.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    // Side walls + bottom disc, normals facing inward (no top / opening).
    private static Mesh CreateOpenCylinderMesh(float radius, float height, int segments)
    {
        var mesh = new Mesh();
        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        var halfH = height * 0.5f;

        for (var s = 0; s < segments; s++)
        {
            var a0 = (float)s / segments * Mathf.PI * 2.0f;
            var a1 = (float)(s + 1) / segments * Mathf.PI * 2.0f;
            var n = -new Vector3(Mathf.Cos((a0 + a1) * 0.5f), 0.0f, Mathf.Sin((a0 + a1) * 0.5f)).normalized;
            var i = verts.Count;
            verts.Add(new Vector3(Mathf.Cos(a0) * radius, -halfH, Mathf.Sin(a0) * radius));
            verts.Add(new Vector3(Mathf.Cos(a1) * radius, -halfH, Mathf.Sin(a1) * radius));
            verts.Add(new Vector3(Mathf.Cos(a1) * radius, halfH, Mathf.Sin(a1) * radius));
            verts.Add(new Vector3(Mathf.Cos(a0) * radius, halfH, Mathf.Sin(a0) * radius));
            normals.Add(n); normals.Add(n); normals.Add(n); normals.Add(n);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(0, 1));
            tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
        }

        var center = verts.Count;
        verts.Add(new Vector3(0, -halfH, 0));
        normals.Add(Vector3.up);
        uvs.Add(new Vector2(0.5f, 0.5f));
        for (var s = 0; s < segments; s++)
        {
            var a0 = (float)s / segments * Mathf.PI * 2.0f;
            var a1 = (float)(s + 1) / segments * Mathf.PI * 2.0f;
            var i = verts.Count;
            verts.Add(new Vector3(Mathf.Cos(a0) * radius, -halfH, Mathf.Sin(a0) * radius));
            verts.Add(new Vector3(Mathf.Cos(a1) * radius, -halfH, Mathf.Sin(a1) * radius));
            normals.Add(Vector3.up); normals.Add(Vector3.up);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0));
            tris.Add(center); tris.Add(i + 1); tris.Add(i);
        }

        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();

        // Guarantee each triangle's winding matches its normal.
        var triangles = mesh.triangles;
        var positions = mesh.vertices;
        var faceNormals = mesh.normals;
        for (var t = 0; t < triangles.Length; t += 3)
        {
            var a = positions[triangles[t]];
            var b = positions[triangles[t + 1]];
            var c = positions[triangles[t + 2]];
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), faceNormals[triangles[t]]) < 0.0f)
            {
                var tmp = triangles[t + 1];
                triangles[t + 1] = triangles[t + 2];
                triangles[t + 2] = tmp;
            }
        }
        mesh.triangles = triangles;
        return mesh;
    }
}
#endif
