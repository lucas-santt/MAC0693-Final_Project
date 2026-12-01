using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Ferramentas para separar as paredes do modelo em trechos e marcar o tipo de cada um.
///
///  - Separar Paredes em Trechos: divide cada malha com tag 'Wall' dentro de 'Walls' em partes conectadas
///    (um objeto por trecho), mantendo posição, material e a escala usada para esticar a altura.
///    Sugere o tipo: trechos na borda externa da casa (fachada) e pilares = Estrutural; o resto = Alvenaria.
///  - Marcar como Estrutural / Alvenaria: muda o tipo dos objetos selecionados.
///  - Mostrar/Ocultar Tipos na Scene: liga/desliga os contornos vermelho/verde.
/// </summary>
public static class WallSplitter
{
    private const string WallTag = "Wall";
    private const string MenuRoot = "Tools/MAC0693/Paredes/";
    private const float WeldPrecision = 1000f;     // solda vértices a cada 1 mm (espaço local da malha)
    private const float FacadeTolerance = 0.3f;    // trecho a até 30 cm da borda externa = fachada

    [MenuItem(MenuRoot + "Separar Paredes em Trechos")]
    public static void SplitWalls()
    {
        if (Application.isPlaying)
        {
            EditorUtility.DisplayDialog("Separar Paredes", "Saia do Play Mode antes de rodar a ferramenta.", "OK");
            return;
        }

        List<Renderer> sources = FindSourceWalls(out Transform wallsContainer);
        if (sources.Count == 0)
        {
            EditorUtility.DisplayDialog("Separar Paredes",
                "Nenhuma parede para separar: procurei objetos com tag 'Wall' e malha própria dentro de 'Walls'.", "OK");
            return;
        }

        if (!EditorUtility.DisplayDialog("Separar Paredes",
                $"{sources.Count} malha(s) de parede serão divididas em trechos.\n\n" +
                "Os originais serão desativados (não apagados). Depois confira as cores na janela Scene: " +
                "vermelho = estrutural, verde = alvenaria.",
                "Separar", "Cancelar"))
        {
            return;
        }

        var scene = sources[0].gameObject.scene;
        string folder = EnsureFolder($"Assets/Models/Baked/{scene.name}/Paredes");

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Separar Paredes em Trechos");

        var created = new List<GameObject>();
        var report = new List<string>();

        try
        {
            for (int s = 0; s < sources.Count; s++)
            {
                Renderer source = sources[s];
                EditorUtility.DisplayProgressBar("Separar Paredes", source.name, (float)s / sources.Count);

                List<GameObject> parts = SplitOne(source, folder, out string error);
                if (error != null)
                {
                    Debug.LogError($"[WallSplitter] {error}", source);
                    continue;
                }

                created.AddRange(parts);
                report.Add($"{source.name}: {parts.Count} trecho(s)");

                Undo.RecordObject(source.gameObject, "Desativar original");
                source.gameObject.tag = "Untagged";
                source.gameObject.name += " (original)";
                source.gameObject.SetActive(false);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        // Tipo sugerido: fachada (borda externa) e pilares = estrutural
        AssignSuggestedTypes(created, wallsContainer);

        AssetDatabase.SaveAssets();

        // O teto (se existir) passa a conhecer os trechos novos
        foreach (CeilingWalls c in Object.FindObjectsByType<CeilingWalls>(FindObjectsSortMode.None)) c.Rebuild();

        Undo.CollapseUndoOperations(group);
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.objects = created.ToArray();
        WallInfo.showGizmos = true;
        SceneView.RepaintAll();

        int structural = created.Count(g => g.GetComponent<WallInfo>().IsStructural);
        Debug.Log($"[WallSplitter] {created.Count} trecho(s) criados ({structural} estruturais sugeridos, " +
                  $"{created.Count - structural} de alvenaria).\n" + string.Join("\n", report));

        EditorUtility.DisplayDialog("Separar Paredes",
            $"{created.Count} trecho(s) criados.\n\nSugestão: {structural} estrutural(is) (fachada) e " +
            $"{created.Count - structural} de alvenaria.\n\nPara corrigir, selecione trechos na Scene e use " +
            "Tools > MAC0693 > Paredes > Marcar como Estrutural / Alvenaria. Depois salve a cena.",
            "OK");
    }

    [MenuItem(MenuRoot + "Marcar como Estrutural")]
    public static void MarkStructural() => MarkSelection(WallInfo.WallType.Estrutural);

    [MenuItem(MenuRoot + "Marcar como Alvenaria")]
    public static void MarkMasonry() => MarkSelection(WallInfo.WallType.Alvenaria);

    [MenuItem(MenuRoot + "Mostrar ou Ocultar Tipos na Scene")]
    public static void ToggleGizmos()
    {
        WallInfo.showGizmos = !WallInfo.showGizmos;
        SceneView.RepaintAll();
    }

    [MenuItem(MenuRoot + "Marcar como Estrutural", true)]
    [MenuItem(MenuRoot + "Marcar como Alvenaria", true)]
    private static bool HasWallSelection() => GetSelectedWalls().Count > 0;

    private static void MarkSelection(WallInfo.WallType type)
    {
        List<GameObject> walls = GetSelectedWalls();
        Undo.IncrementCurrentGroup();
        foreach (GameObject go in walls)
        {
            WallInfo info = go.GetComponent<WallInfo>();
            if (info == null) info = Undo.AddComponent<WallInfo>(go);
            Undo.RecordObject(info, "Marcar tipo de parede");
            info.type = type;
            EditorUtility.SetDirty(info);
        }
        if (walls.Count > 0) EditorSceneManager.MarkSceneDirty(walls[0].scene);
        SceneView.RepaintAll();
        Debug.Log($"[WallSplitter] {walls.Count} trecho(s) marcados como {type}.");
    }

    // Seleção -> objetos de parede (clicar numa peça filha também vale)
    private static List<GameObject> GetSelectedWalls()
    {
        var result = new List<GameObject>();
        foreach (GameObject go in Selection.gameObjects)
        {
            for (Transform t = go.transform; t != null; t = t.parent)
            {
                if (t.CompareTag(WallTag) || t.GetComponent<WallInfo>() != null)
                {
                    if (!result.Contains(t.gameObject)) result.Add(t.gameObject);
                    break;
                }
            }
        }
        return result;
    }

    // Malhas de parede ainda não separadas: tag Wall, malha própria, dentro de 'Walls', sem WallInfo
    private static List<Renderer> FindSourceWalls(out Transform wallsContainer)
    {
        wallsContainer = null;
        var result = new List<Renderer>();
        foreach (GameObject go in GameObject.FindGameObjectsWithTag(WallTag))
        {
            Transform container = FindAncestor(go.transform, "Walls");
            if (container == null) continue;
            if (go.GetComponent<WallInfo>() != null) continue;
            if (!go.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
            if (!go.TryGetComponent(out Renderer r)) continue;

            wallsContainer = container;
            result.Add(r);
        }
        return result;
    }

    private static List<GameObject> SplitOne(Renderer source, string folder, out string error)
    {
        error = null;
        var created = new List<GameObject>();
        Mesh mesh = source.GetComponent<MeshFilter>().sharedMesh;

        var vertices = new List<Vector3>();
        mesh.GetVertices(vertices);
        if (vertices.Count == 0)
        {
            error = $"Não consegui ler a malha '{mesh.name}'. Selecione o .fbx, marque Read/Write na aba Model, clique em Apply e rode de novo.";
            return created;
        }

        // 1) Solda vértices pela posição (o modelo duplica vértices nas quinas por causa das normais)
        var weldIds = new int[vertices.Count];
        var byPosition = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < vertices.Count; i++)
        {
            Vector3 v = vertices[i] * WeldPrecision;
            var key = new Vector3Int(Mathf.RoundToInt(v.x), Mathf.RoundToInt(v.y), Mathf.RoundToInt(v.z));
            if (!byPosition.TryGetValue(key, out int id))
            {
                id = byPosition.Count;
                byPosition[key] = id;
            }
            weldIds[i] = id;
        }

        // 2) Union-find: triângulos que compartilham um vértice soldado pertencem ao mesmo trecho
        var parent = new int[byPosition.Count];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
        void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[b] = a; }

        int subMeshCount = mesh.subMeshCount;
        var subIndices = new int[subMeshCount][];
        for (int s = 0; s < subMeshCount; s++)
        {
            subIndices[s] = mesh.GetTopology(s) == MeshTopology.Triangles ? mesh.GetIndices(s) : new int[0];
            int[] idx = subIndices[s];
            for (int t = 0; t + 2 < idx.Length; t += 3)
            {
                Union(weldIds[idx[t]], weldIds[idx[t + 1]]);
                Union(weldIds[idx[t]], weldIds[idx[t + 2]]);
            }
        }

        // 3) Agrupa os triângulos por componente
        var components = new Dictionary<int, List<int>[]>(); // raiz -> índices por submalha
        for (int s = 0; s < subMeshCount; s++)
        {
            int[] idx = subIndices[s];
            for (int t = 0; t + 2 < idx.Length; t += 3)
            {
                int root = Find(weldIds[idx[t]]);
                if (!components.TryGetValue(root, out List<int>[] lists))
                {
                    lists = new List<int>[subMeshCount];
                    for (int k = 0; k < subMeshCount; k++) lists[k] = new List<int>();
                    components[root] = lists;
                }
                lists[s].Add(idx[t]);
                lists[s].Add(idx[t + 1]);
                lists[s].Add(idx[t + 2]);
            }
        }

        if (components.Count <= 1)
        {
            Debug.LogWarning($"[WallSplitter] '{source.name}' é uma peça única (tudo conectado); ficou como um trecho só.", source);
        }

        // Atributos da malha original
        var normals = new List<Vector3>(); mesh.GetNormals(normals);
        var tangents = new List<Vector4>(); mesh.GetTangents(tangents);
        var colors = new List<Color>(); mesh.GetColors(colors);
        var uvs = new List<Vector4>[8];
        for (int ch = 0; ch < 8; ch++) { uvs[ch] = new List<Vector4>(); mesh.GetUVs(ch, uvs[ch]); }

        // Ordena os trechos da esquerda para a direita (x) para nomes previsíveis
        var ordered = components.Values
            .OrderBy(lists => lists.SelectMany(l => l).Min(i => vertices[i].x))
            .ToList();

        int n = 0;
        foreach (List<int>[] lists in ordered)
        {
            n++;
            Mesh part = BuildPartMesh(lists, vertices, normals, tangents, colors, uvs);
            part.name = $"{MakeSafe(source.name)}_trecho_{n:00}";
            AssetDatabase.CreateAsset(part, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{part.name}.asset"));

            var go = new GameObject($"{source.name} - Trecho {n:00}");
            Undo.RegisterCreatedObjectUndo(go, "Criar trecho de parede");
            go.tag = WallTag;
            go.layer = source.gameObject.layer;

            // Mesmo pai e mesma transformação do original: a escala Z continua esticando a altura
            go.transform.SetParent(source.transform.parent, false);
            go.transform.localPosition = source.transform.localPosition;
            go.transform.localRotation = source.transform.localRotation;
            go.transform.localScale = source.transform.localScale;
            go.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + n);

            go.AddComponent<MeshFilter>().sharedMesh = part;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = source.sharedMaterials;
            mr.shadowCastingMode = source.shadowCastingMode;
            mr.receiveShadows = source.receiveShadows;
            go.AddComponent<MeshCollider>().sharedMesh = part;

            if (source.TryGetComponent(out WallProperties props))
            {
                WallProperties copy = go.AddComponent<WallProperties>();
                EditorUtility.CopySerialized(props, copy);
            }

            go.AddComponent<WallInfo>();
            created.Add(go);
        }

        return created;
    }

    private static Mesh BuildPartMesh(List<int>[] lists, List<Vector3> vertices, List<Vector3> normals,
                                      List<Vector4> tangents, List<Color> colors, List<Vector4>[] uvs)
    {
        var remap = new Dictionary<int, int>();
        var used = new List<int>();
        foreach (List<int> l in lists)
        {
            foreach (int i in l)
            {
                if (!remap.ContainsKey(i)) { remap[i] = used.Count; used.Add(i); }
            }
        }

        var mesh = new Mesh();
        if (used.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

        mesh.SetVertices(used.Select(i => vertices[i]).ToList());
        if (normals.Count == vertices.Count) mesh.SetNormals(used.Select(i => normals[i]).ToList());
        if (tangents.Count == vertices.Count) mesh.SetTangents(used.Select(i => tangents[i]).ToList());
        if (colors.Count == vertices.Count) mesh.SetColors(used.Select(i => colors[i]).ToList());
        for (int ch = 0; ch < 8; ch++)
        {
            if (uvs[ch].Count == vertices.Count) mesh.SetUVs(ch, used.Select(i => uvs[ch][i]).ToList());
        }

        mesh.subMeshCount = lists.Length;
        for (int s = 0; s < lists.Length; s++)
        {
            mesh.SetIndices(lists[s].Select(i => remap[i]).ToArray(), MeshTopology.Triangles, s);
        }

        mesh.RecalculateBounds();
        return mesh;
    }

    // Fachada e pilares = estrutural; o resto = alvenaria
    private static void AssignSuggestedTypes(List<GameObject> parts, Transform wallsContainer)
    {
        if (parts.Count == 0) return;

        Bounds house = parts[0].GetComponent<Renderer>().bounds;
        foreach (GameObject p in parts) house.Encapsulate(p.GetComponent<Renderer>().bounds);

        foreach (GameObject p in parts)
        {
            Bounds b = p.GetComponent<Renderer>().bounds;
            bool onFacade = b.min.x - house.min.x < FacadeTolerance || house.max.x - b.max.x < FacadeTolerance
                         || b.min.z - house.min.z < FacadeTolerance || house.max.z - b.max.z < FacadeTolerance;
            p.GetComponent<WallInfo>().type = onFacade ? WallInfo.WallType.Estrutural : WallInfo.WallType.Alvenaria;
        }

        // Pilares (tag Wall dentro de 'Columns') = estrutural
        Transform root = wallsContainer != null ? wallsContainer.parent : null;
        Transform columns = root != null ? root.Find("Columns") : null;
        if (columns != null)
        {
            foreach (Transform t in columns.GetComponentsInChildren<Transform>(true))
            {
                if (!t.CompareTag(WallTag)) continue;
                WallInfo info = t.GetComponent<WallInfo>();
                if (info == null) info = Undo.AddComponent<WallInfo>(t.gameObject);
                info.type = WallInfo.WallType.Estrutural;
            }
        }

        // Fechamentos de vão criados pelo WallGapFiller = alvenaria
        if (wallsContainer != null)
        {
            foreach (Transform t in wallsContainer)
            {
                if (!t.name.StartsWith("Fechamento de v")) continue;
                WallInfo info = t.GetComponent<WallInfo>();
                if (info == null) info = Undo.AddComponent<WallInfo>(t.gameObject);
                info.type = WallInfo.WallType.Alvenaria;
            }
        }
    }

    private static Transform FindAncestor(Transform t, string name)
    {
        for (Transform p = t.parent; p != null; p = p.parent)
        {
            if (p.name == name) return p;
        }
        return null;
    }

    private static string EnsureFolder(string path)
    {
        string[] parts = path.Split('/');
        string current = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = $"{current}/{parts[i]}";
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
            current = next;
        }
        return current;
    }

    private static string MakeSafe(string name)
    {
        foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }
}
