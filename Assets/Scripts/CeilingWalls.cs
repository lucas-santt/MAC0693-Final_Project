using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Liga as paredes ao teto (design v2: teto fixo, apoiado na estrutura).
/// Coloque este componente no objeto "Teto".
///
/// - Paredes e pilares ESTRUTURAIS vão sempre do chão até o teto (mover o teto estica/encolhe só eles).
/// - Paredes de ALVENARIA têm altura própria, entre o mínimo e o teto: o teto só as encolhe se descer abaixo delas.
/// - O User.cs usa SetWallHeight para mudar a altura de uma parede de alvenaria em metros.
///
/// A altura é aplicada pela escala Z local, como no resto do projeto.
/// </summary>
[ExecuteAlways]
public class CeilingWalls : MonoBehaviour
{
    [Tooltip("Objetos cujos filhos com a tag 'Wall' são controlados. Se vazio, usa 'Walls' e 'Columns' irmãos do teto.")]
    public Transform[] wallContainers;

    private const string WallTag = "Wall";

    // Topo e base em função da escala Z: topo = offset + s * heightPerScale; base = bottomOffset + s * bottomPerScale
    // (com o pivô no chão, a base não muda; a fórmula geral cobre malhas com o pivô em outro lugar)
    private struct WallEntry
    {
        public Transform wall;
        public Renderer renderer;
        public float offset;
        public float heightPerScale;
        public float bottomOffset;
        public float bottomPerScale;

        public float Top(float s) => offset + s * heightPerScale;
        public float Bottom(float s) => bottomOffset + s * bottomPerScale;
    }

    private static readonly List<CeilingWalls> instances = new List<CeilingWalls>();

    private readonly List<WallEntry> walls = new List<WallEntry>();
    private Renderer ceilingRenderer;
    private float lastCeilingBottom = float.NaN;

    /// <summary>Retorna o teto que controla esta parede, se houver.</summary>
    public static CeilingWalls FindFor(Transform wall)
    {
        foreach (CeilingWalls c in instances)
        {
            if (c.IndexOf(wall) >= 0) return c;
        }
        return null;
    }

    void OnEnable()
    {
        ceilingRenderer = GetComponent<Renderer>();
        CollectWalls();
        if (!instances.Contains(this)) instances.Add(this);
        lastCeilingBottom = float.NaN;
        ApplyIfMoved();
    }

    void OnDisable()
    {
        instances.Remove(this);
    }

    void OnValidate()
    {
        if (isActiveAndEnabled)
        {
            CollectWalls();
            lastCeilingBottom = float.NaN;
        }
    }

    void Update()
    {
        ApplyIfMoved();
    }

    /// <summary>Recarrega a lista de paredes (ex.: depois de cortar paredes ou criar um fechamento de vão).</summary>
    public void Rebuild()
    {
        CollectWalls();
        lastCeilingBottom = float.NaN;
        ApplyIfMoved();
    }

    /// <summary>Altura (y) da face de baixo do teto.</summary>
    public float CeilingBottom => ceilingRenderer != null ? ceilingRenderer.bounds.min.y : transform.position.y;

    /// <summary>Altura atual da parede (m) e a altura máxima permitida (até o teto).</summary>
    public bool TryGetHeight(Transform wall, out float height, out float maxHeight)
    {
        height = maxHeight = 0f;
        int i = IndexOf(wall);
        if (i < 0) return false;

        WallEntry e = walls[i];
        float s = e.wall.localScale.z;
        height = e.Top(s) - e.Bottom(s);

        // Altura com o topo encostando no teto
        float sCeil = (CeilingBottom - e.offset) / e.heightPerScale;
        maxHeight = e.Top(sCeil) - e.Bottom(sCeil);
        return true;
    }

    /// <summary>Define a altura da parede em metros (limitada ao teto). Não move o teto.</summary>
    public void SetWallHeight(Transform wall, float height)
    {
        int i = IndexOf(wall);
        if (i < 0) return;

        WallEntry e = walls[i];
        float perScale = e.heightPerScale - e.bottomPerScale;
        if (perScale <= 1e-6f) return;

        float s = (height - (e.offset - e.bottomOffset)) / perScale;
        if (e.Top(s) > CeilingBottom) s = (CeilingBottom - e.offset) / e.heightPerScale;
        SetScaleZ(e, s);
    }

    private int IndexOf(Transform wall)
    {
        for (int i = 0; i < walls.Count; i++)
        {
            if (walls[i].wall == wall) return i;
        }
        return -1;
    }

    private void ApplyIfMoved()
    {
        float ceiling = CeilingBottom;
        if (Mathf.Approximately(ceiling, lastCeilingBottom)) return;
        lastCeilingBottom = ceiling;

        foreach (WallEntry e in walls)
        {
            if (e.wall == null) continue;

            if (WallInfo.TypeOf(e.wall) == WallInfo.WallType.Estrutural)
            {
                SetTop(e, ceiling);                 // estrutural: sempre até o teto
            }
            else
            {
                if (e.Top(e.wall.localScale.z) > ceiling) SetTop(e, ceiling); // alvenaria: só encolhe se o teto descer abaixo dela
            }
        }
    }

    private static void SetTop(WallEntry e, float top) => SetScaleZ(e, (top - e.offset) / e.heightPerScale);

    private static void SetScaleZ(WallEntry e, float scaleZ)
    {
        if (scaleZ <= 0f) return;

        Vector3 s = e.wall.localScale;
        if (Mathf.Approximately(s.z, scaleZ)) return;
        e.wall.localScale = new Vector3(s.x, s.y, scaleZ);

#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            UnityEditor.EditorUtility.SetDirty(e.wall);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(e.wall.gameObject.scene);
        }
#endif
    }

    private void CollectWalls()
    {
        walls.Clear();

        foreach (Transform container in GetContainers())
        {
            foreach (Transform t in container.GetComponentsInChildren<Transform>(true))
            {
                if (!t.CompareTag(WallTag)) continue;
                Renderer r = t.GetComponentInChildren<Renderer>();
                if (r == null || IndexOf(t) >= 0) continue;

                if (TryMeasure(t, r, out WallEntry entry))
                {
                    walls.Add(entry);
                }
                else
                {
                    Debug.LogWarning($"[CeilingWalls] Esticar a escala Z de '{t.name}' não aumenta a altura; parede ignorada.", t);
                }
            }
        }
    }

    private IEnumerable<Transform> GetContainers()
    {
        if (wallContainers != null && wallContainers.Length > 0)
        {
            foreach (Transform c in wallContainers)
            {
                if (c != null) yield return c;
            }
            yield break;
        }

        Transform root = transform.parent;
        if (root == null) yield break;

        foreach (Transform child in root)
        {
            if (child.name == "Walls" || child.name == "Columns") yield return child;
        }
    }

    // Mede como o topo da parede varia com a escala Z (testando duas escalas e voltando à original)
    private static bool TryMeasure(Transform wall, Renderer r, out WallEntry entry)
    {
        Vector3 original = wall.localScale;
        float s0 = original.z;
        float s1 = Mathf.Approximately(s0, 0f) ? 1f : s0 * 1.25f;

        float top0 = r.bounds.max.y, bottom0 = r.bounds.min.y;
        wall.localScale = new Vector3(original.x, original.y, s1);
        float top1 = r.bounds.max.y, bottom1 = r.bounds.min.y;
        wall.localScale = original;

        float heightPerScale = (top1 - top0) / (s1 - s0);
        float bottomPerScale = (bottom1 - bottom0) / (s1 - s0);
        entry = new WallEntry
        {
            wall = wall,
            renderer = r,
            heightPerScale = heightPerScale,
            offset = top0 - heightPerScale * s0,
            bottomPerScale = bottomPerScale,
            bottomOffset = bottom0 - bottomPerScale * s0,
        };
        return heightPerScale > 1e-6f;
    }
}
