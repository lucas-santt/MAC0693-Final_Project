using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tools > MAC0693 > Tornar Selecionados Móveis:
/// coloca a tag 'Moveable' nos objetos selecionados e um MeshCollider em cada malha deles que ainda não tem collider,
/// para o laser do User.cs conseguir agarrar, mover e girar. Tudo pode ser desfeito com Ctrl+Z.
/// </summary>
public static class MakeMoveable
{
    private const string MoveableTag = "Moveable";

    [MenuItem("Tools/MAC0693/Tornar Selecionados Móveis")]
    public static void MakeSelectionMoveable()
    {
        GameObject[] selection = Selection.gameObjects;
        if (selection.Length == 0)
        {
            EditorUtility.DisplayDialog("Tornar Móvel", "Selecione o objeto (ex.: a TV) na janela Scene ou na Hierarchy primeiro.", "OK");
            return;
        }

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Tornar Selecionados Móveis");

        var warnings = new List<string>();
        int colliders = 0;

        foreach (GameObject go in selection)
        {
            if (go.CompareTag("Wall"))
            {
                warnings.Add($"'{go.name}' é uma parede (tag Wall) e foi ignorado.");
                continue;
            }

            Undo.RecordObject(go, "Tag Moveable");
            go.tag = MoveableTag;

            // Collider em cada malha (o laser precisa de collider para acertar o objeto)
            foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.GetComponent<Collider>() != null) continue;
                MeshCollider mc = Undo.AddComponent<MeshCollider>(mf.gameObject);
                mc.sharedMesh = mf.sharedMesh;
                colliders++;
            }

            // Filho de um objeto esticado (escala não uniforme): ao girar, a malha distorce
            Transform parent = go.transform.parent;
            if (parent != null && !IsUniform(parent.lossyScale))
            {
                warnings.Add($"'{go.name}' está dentro de '{parent.name}', que tem escala distorcida: rode Tools > MAC0693 > Normalizar Móveis para ele girar sem deformar.");
            }
        }

        Undo.CollapseUndoOperations(group);
        EditorSceneManager.MarkSceneDirty(selection[0].scene);

        string message = $"{selection.Length} objeto(s) agora com a tag '{MoveableTag}' ({colliders} collider(s) adicionados).";
        if (warnings.Count > 0) message += "\n\n" + string.Join("\n", warnings);
        Debug.Log("[MakeMoveable] " + message);
        EditorUtility.DisplayDialog("Tornar Móvel", message + "\n\nSalve a cena (Ctrl+S).", "OK");
    }

    [MenuItem("Tools/MAC0693/Tornar Selecionados Móveis", true)]
    private static bool HasSelection() => Selection.gameObjects.Length > 0 && !Application.isPlaying;

    private static bool IsUniform(Vector3 s)
    {
        float ax = Mathf.Abs(s.x), ay = Mathf.Abs(s.y), az = Mathf.Abs(s.z);
        float max = Mathf.Max(ax, Mathf.Max(ay, az)), min = Mathf.Min(ax, Mathf.Min(ay, az));
        return max > 0f && (max - min) / max < 0.01f;
    }
}
