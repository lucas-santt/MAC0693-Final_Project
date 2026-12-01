using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Corta um trecho de parede em dois, com um plano vertical perpendicular à parede no ponto clicado.
/// Uso: Tools > MAC0693 > Paredes > Cortar Parede (clique). Clique na face da parede onde quer separar
/// (perto de uma quina, o corte gruda nela). Pode cortar várias vezes; Esc encerra.
/// As duas partes herdam o tipo (WallInfo), o material e a transformação do trecho original.
/// </summary>
public static class WallCutter
{
    private const string WallTag = "Wall";
    private const float SnapDistance = 0.12f;   // gruda em quinas a até 12 cm
    private const float Eps = 1e-5f;

    private static bool active;
    private static bool hasPreview;
    private static Vector3 previewPoint;
    private static Vector3 previewAxis;
    private static Bounds previewBounds;

    [MenuItem("Tools/MAC0693/Paredes/Cortar Parede (clique)")]
    public static void Begin()
    {
        if (Application.isPlaying)
        {
            EditorUtility.DisplayDialog("Cortar Parede", "Saia do Play Mode antes de cortar.", "OK");
            return;
        }
        if (active) return;
        active = true;
        SceneView.duringSceneGui += OnSceneGUI;
        SceneView.lastActiveSceneView?.Focus();
        SceneView.lastActiveSceneView?.ShowNotification(
            new GUIContent("Clique na parede onde quer cortar (perto da quina). Esc para terminar."), 5f);
    }

    private static void End()
    {
        active = false;
        hasPreview = false;
        SceneView.duringSceneGui -= OnSceneGUI;
        SceneView.RepaintAll();
    }

    private static void OnSceneGUI(SceneView view)
    {
        Event e = Event.current;
        HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));

        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
        {
            End();
            e.Use();
            return;
        }

        if (e.type == EventType.MouseMove || e.type == EventType.MouseDrag)
        {
            hasPreview = TryGetCut(HandleUtility.GUIPointToWorldRay(e.mousePosition),
                                   out _, out previewPoint, out previewAxis, out previewBounds);
            view.Repaint();
        }

        if (e.type == EventType.Repaint && hasPreview) DrawPreview();

        if (e.type == EventType.MouseDown && e.button == 0 && !e.alt)
        {
            e.Use();
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (TryGetCut(ray, out GameObject wall, out Vector3 point, out Vector3 axis, out _))
            {
                Cut(wall, point, axis);
            }
            else
            {
                view.ShowNotification(new GUIContent("Clique na face de uma parede (tag Wall)."), 2f);
            }
        }
    }

    // Plano de corte: passa pelo ponto, com normal ao longo da parede (perpendicular à face clicada)
    private static bool TryGetCut(Ray ray, out GameObject wall, out Vector3 point, out Vector3 axis, out Bounds bounds)
    {
        wall = null; point = default; axis = default; bounds = default;
        if (!Physics.Raycast(ray, out RaycastHit hit, 500f, ~0, QueryTriggerInteraction.Ignore)) return false;

        Transform t = hit.collider.transform;
        if (!t.CompareTag(WallTag) || !t.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) return false;

        Vector3 faceNormal = Vector3.ProjectOnPlane(hit.normal, Vector3.up);
        if (faceNormal.sqrMagnitude < 0.25f) return false; // clicou no topo/base: sem direção de parede

        wall = t.gameObject;
        axis = Vector3.Cross(Vector3.up, faceNormal.normalized).normalized;
        point = SnapToCorner(mf, hit.point, axis);
        bounds = t.GetComponent<Renderer>().bounds;
        return true;
    }

    // Gruda o corte na quina mais próxima (vértice da malha) ao longo do eixo da parede
    private static Vector3 SnapToCorner(MeshFilter mf, Vector3 point, Vector3 axis)
    {
        var verts = new List<Vector3>();
        mf.sharedMesh.GetVertices(verts);
        Matrix4x4 m = mf.transform.localToWorldMatrix;

        float target = Vector3.Dot(point, axis);
        float best = float.MaxValue, bestProj = target;
        foreach (Vector3 v in verts)
        {
            float proj = Vector3.Dot(m.MultiplyPoint3x4(v), axis);
            float d = Mathf.Abs(proj - target);
            if (d < best) { best = d; bestProj = proj; }
        }
        return best <= SnapDistance ? point + axis * (bestProj - target) : point;
    }

    private static void DrawPreview()
    {
        Vector3 side = Vector3.Cross(previewAxis, Vector3.up).normalized;
        float halfWidth = Mathf.Max(previewBounds.extents.x, previewBounds.extents.z) + 0.2f;
        float bottom = previewBounds.min.y, top = previewBounds.max.y;
        Vector3 p = previewPoint;

        Vector3[] quad =
        {
            new Vector3(p.x, bottom, p.z) - side * halfWidth,
            new Vector3(p.x, top, p.z) - side * halfWidth,
            new Vector3(p.x, top, p.z) + side * halfWidth,
            new Vector3(p.x, bottom, p.z) + side * halfWidth,
        };
        Handles.DrawSolidRectangleWithOutline(quad, new Color(1f, 0.2f, 0.1f, 0.15f), new Color(1f, 0.3f, 0.1f, 1f));
    }

    // ---------------------------------------------------------------- corte

    private struct Vert
    {
        public Vector3 pos, normal;
        public Vector2 uv0, uv1;

        public static Vert Lerp(Vert a, Vert b, float t) => new Vert
        {
            pos = Vector3.Lerp(a.pos, b.pos, t),
            normal = Vector3.Lerp(a.normal, b.normal, t).normalized,
            uv0 = Vector2.Lerp(a.uv0, b.uv0, t),
            uv1 = Vector2.Lerp(a.uv1, b.uv1, t),
        };
    }

    private class Builder
    {
        public readonly List<Vector3> pos = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Vector2> uv0 = new List<Vector2>(), uv1 = new List<Vector2>();
        public readonly List<int>[] tris;

        public Builder(int subMeshes)
        {
            tris = new List<int>[subMeshes];
            for (int i = 0; i < subMeshes; i++) tris[i] = new List<int>();
        }

        public int Add(Vert v)
        {
            pos.Add(v.pos); normals.Add(v.normal); uv0.Add(v.uv0); uv1.Add(v.uv1);
            return pos.Count - 1;
        }

        public void AddPolygon(List<Vert> poly, int sub)
        {
            if (poly.Count < 3) return;
            int first = Add(poly[0]);
            int prev = Add(poly[1]);
            for (int i = 2; i < poly.Count; i++)
            {
                int cur = Add(poly[i]);
                tris[sub].Add(first); tris[sub].Add(prev); tris[sub].Add(cur);
                prev = cur;
            }
        }

        public bool IsEmpty => pos.Count == 0;

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name };
            if (pos.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(pos);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.subMeshCount = tris.Length;
            for (int s = 0; s < tris.Length; s++) mesh.SetTriangles(tris[s], s);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }
    }

    private static void Cut(GameObject wall, Vector3 worldPoint, Vector3 worldAxis)
    {
        MeshFilter mf = wall.GetComponent<MeshFilter>();
        Mesh mesh = mf.sharedMesh;

        var positions = new List<Vector3>(); mesh.GetVertices(positions);
        if (positions.Count == 0)
        {
            EditorUtility.DisplayDialog("Cortar Parede", "Não consegui ler a malha. Ative Read/Write no .fbx e tente de novo.", "OK");
            return;
        }
        var normals = new List<Vector3>(); mesh.GetNormals(normals);
        var uv0 = new List<Vector2>(); mesh.GetUVs(0, uv0);
        var uv1 = new List<Vector2>(); mesh.GetUVs(1, uv1);

        // Plano no espaço local da malha (normais de plano transformam pela transposta)
        Matrix4x4 l2w = wall.transform.localToWorldMatrix;
        Vector3 localPoint = wall.transform.InverseTransformPoint(worldPoint);
        Vector3 localNormal = l2w.transpose.MultiplyVector(worldAxis).normalized;
        var plane = new Plane(localNormal, localPoint);

        Vert V(int i) => new Vert
        {
            pos = positions[i],
            normal = normals.Count == positions.Count ? normals[i] : Vector3.up,
            uv0 = uv0.Count == positions.Count ? uv0[i] : Vector2.zero,
            uv1 = uv1.Count == positions.Count ? uv1[i] : Vector2.zero,
        };

        int subs = mesh.subMeshCount;
        var front = new Builder(subs);
        var back = new Builder(subs);
        var cutSegments = new List<(Vector3, Vector3)>();

        for (int s = 0; s < subs; s++)
        {
            if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
            int[] idx = mesh.GetIndices(s);
            for (int t = 0; t + 2 < idx.Length; t += 3)
            {
                var tri = new[] { V(idx[t]), V(idx[t + 1]), V(idx[t + 2]) };
                var d = new[] { plane.GetDistanceToPoint(tri[0].pos), plane.GetDistanceToPoint(tri[1].pos), plane.GetDistanceToPoint(tri[2].pos) };
                for (int k = 0; k < 3; k++) if (Mathf.Abs(d[k]) < Eps) d[k] = 0f; // vértice sobre o plano

                if (d[0] >= -Eps && d[1] >= -Eps && d[2] >= -Eps) { front.AddPolygon(new List<Vert>(tri), s); continue; }
                if (d[0] <= Eps && d[1] <= Eps && d[2] <= Eps) { back.AddPolygon(new List<Vert>(tri), s); continue; }

                // Triângulo atravessa o plano: recorta (Sutherland-Hodgman) para cada lado
                var frontPoly = new List<Vert>();
                var backPoly = new List<Vert>();
                var crossings = new List<Vector3>();
                for (int i = 0; i < 3; i++)
                {
                    int j = (i + 1) % 3;
                    Vert a = tri[i], b = tri[j];
                    float da = d[i], db = d[j];

                    // Vértice sobre o plano pertence aos dois lados e faz parte da linha de corte
                    if (da >= 0f) frontPoly.Add(a);
                    if (da <= 0f) backPoly.Add(a);
                    if (da == 0f) crossings.Add(a.pos);

                    if ((da > 0f && db < 0f) || (da < 0f && db > 0f))
                    {
                        Vert x = Vert.Lerp(a, b, da / (da - db));
                        frontPoly.Add(x);
                        backPoly.Add(x);
                        crossings.Add(x.pos);
                    }
                }
                front.AddPolygon(frontPoly, s);
                back.AddPolygon(backPoly, s);
                if (crossings.Count == 2) cutSegments.Add((crossings[0], crossings[1]));
            }
        }

        if (front.IsEmpty || back.IsEmpty)
        {
            EditorUtility.DisplayDialog("Cortar Parede", "O corte não dividiu a parede (o plano ficou fora dela).", "OK");
            return;
        }

        // Tampas: fecha a face cortada nas duas partes
        foreach (List<Vector3> loop in BuildLoops(cutSegments))
        {
            AddCap(front, loop, -localNormal);
            AddCap(back, loop, localNormal);
        }

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Cortar Parede");

        string folder = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(mesh))?.Replace('\\', '/');
        if (string.IsNullOrEmpty(folder) || !folder.StartsWith("Assets")) folder = "Assets/Models/Baked";

        GameObject a1 = CreatePart(wall, front, folder, "A");
        GameObject a2 = CreatePart(wall, back, folder, "B");

        Undo.DestroyObjectImmediate(wall);
        Undo.CollapseUndoOperations(group);

        foreach (CeilingWalls c in Object.FindObjectsByType<CeilingWalls>(FindObjectsSortMode.None)) c.Rebuild();

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(a1.scene);
        Selection.objects = new Object[] { a1, a2 };
        hasPreview = false;
        SceneView.RepaintAll();
    }

    private static GameObject CreatePart(GameObject source, Builder builder, string folder, string suffix)
    {
        string baseName = source.name;
        Mesh mesh = builder.ToMesh($"{MakeSafe(baseName)}_{suffix}");
        AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{mesh.name}.asset"));

        var go = new GameObject($"{baseName} {suffix}");
        Undo.RegisterCreatedObjectUndo(go, "Criar parte da parede");
        go.tag = source.tag;
        go.layer = source.layer;
        go.transform.SetParent(source.transform.parent, false);
        go.transform.localPosition = source.transform.localPosition;
        go.transform.localRotation = source.transform.localRotation;
        go.transform.localScale = source.transform.localScale;
        go.transform.SetSiblingIndex(source.transform.GetSiblingIndex());

        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer src = source.GetComponent<MeshRenderer>();
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = src.sharedMaterials;
        mr.shadowCastingMode = src.shadowCastingMode;
        mr.receiveShadows = src.receiveShadows;
        go.AddComponent<MeshCollider>().sharedMesh = mesh;

        if (source.TryGetComponent(out WallInfo info)) go.AddComponent<WallInfo>().type = info.type;
        if (source.TryGetComponent(out WallProperties props)) EditorUtility.CopySerialized(props, go.AddComponent<WallProperties>());

        return go;
    }

    // Junta os segmentos do corte em contornos fechados
    private static List<List<Vector3>> BuildLoops(List<(Vector3 a, Vector3 b)> segments)
    {
        Vector3Int Key(Vector3 p) => new Vector3Int(Mathf.RoundToInt(p.x * 1e4f), Mathf.RoundToInt(p.y * 1e4f), Mathf.RoundToInt(p.z * 1e4f));

        var adjacency = new Dictionary<Vector3Int, List<Vector3Int>>();
        var points = new Dictionary<Vector3Int, Vector3>();
        foreach (var (a, b) in segments)
        {
            Vector3Int ka = Key(a), kb = Key(b);
            if (ka == kb) continue;
            points[ka] = a; points[kb] = b;
            if (!adjacency.TryGetValue(ka, out var la)) adjacency[ka] = la = new List<Vector3Int>();
            if (!adjacency.TryGetValue(kb, out var lb)) adjacency[kb] = lb = new List<Vector3Int>();
            if (!la.Contains(kb)) la.Add(kb);
            if (!lb.Contains(ka)) lb.Add(ka);
        }

        var loops = new List<List<Vector3>>();
        var visited = new HashSet<Vector3Int>();
        foreach (Vector3Int start in adjacency.Keys)
        {
            if (visited.Contains(start)) continue;
            var loop = new List<Vector3>();
            Vector3Int prev = start, cur = start;
            while (true)
            {
                visited.Add(cur);
                loop.Add(points[cur]);
                Vector3Int next = default;
                bool found = false;
                foreach (Vector3Int n in adjacency[cur])
                {
                    if (n != prev && !visited.Contains(n)) { next = n; found = true; break; }
                }
                if (!found) break;
                prev = cur; cur = next;
            }
            if (loop.Count >= 3) loops.Add(loop);
        }
        return loops;
    }

    // Triangula um contorno no plano do corte (ear clipping) com a frente virada para 'outward'
    private static void AddCap(Builder builder, List<Vector3> loop, Vector3 outward)
    {
        Vector3 u = Vector3.Cross(outward, Mathf.Abs(outward.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 v = Vector3.Cross(outward, u);
        var pts2 = new List<Vector2>();
        foreach (Vector3 p in loop) pts2.Add(new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, v)));

        var order = new List<int>();
        for (int i = 0; i < loop.Count; i++) order.Add(i);
        if (SignedArea(pts2) < 0f) order.Reverse();

        var tris = new List<int>();
        int guard = 0;
        while (order.Count > 3 && guard++ < 10000)
        {
            bool clipped = false;
            for (int i = 0; i < order.Count; i++)
            {
                int ia = order[(i + order.Count - 1) % order.Count], ib = order[i], ic = order[(i + 1) % order.Count];
                Vector2 a = pts2[ia], b = pts2[ib], c = pts2[ic];
                if (Cross2(b - a, c - b) <= 1e-9f) continue; // vértice côncavo
                bool contains = false;
                foreach (int k in order)
                {
                    if (k == ia || k == ib || k == ic) continue;
                    if (InTriangle(pts2[k], a, b, c)) { contains = true; break; }
                }
                if (contains) continue;
                tris.Add(ia); tris.Add(ib); tris.Add(ic);
                order.RemoveAt(i);
                clipped = true;
                break;
            }
            if (!clipped) break;
        }
        if (order.Count == 3) { tris.Add(order[0]); tris.Add(order[1]); tris.Add(order[2]); }

        for (int t = 0; t + 2 < tris.Count; t += 3)
        {
            Vector3 p0 = loop[tris[t]], p1 = loop[tris[t + 1]], p2 = loop[tris[t + 2]];
            // Unity: a face da frente é a que tem Cross(p1-p0, p2-p0) apontando para fora
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), outward) < 0f) (p1, p2) = (p2, p1);
            var poly = new List<Vert>
            {
                new Vert { pos = p0, normal = outward },
                new Vert { pos = p1, normal = outward },
                new Vert { pos = p2, normal = outward },
            };
            builder.AddPolygon(poly, 0);
        }
    }

    private static float SignedArea(List<Vector2> p)
    {
        float a = 0f;
        for (int i = 0; i < p.Count; i++) a += Cross2(p[i], p[(i + 1) % p.Count]);
        return a * 0.5f;
    }

    private static float Cross2(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    private static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = Cross2(b - a, p - a), d2 = Cross2(c - b, p - b), d3 = Cross2(a - c, p - c);
        bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(neg && pos);
    }

    private static string MakeSafe(string name)
    {
        foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }
}
