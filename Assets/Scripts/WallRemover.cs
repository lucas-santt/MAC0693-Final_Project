using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Desfaz/refaz a remoção de uma parede (a parede é desativada, não apagada).</summary>
public class WallRemovedAction : IUndoableAction
{
    private readonly Transform wall;
    public WallRemovedAction(Transform wall) { this.wall = wall; }

    public string Description => "parede removida";
    public Transform Target => wall;
    public void Undo() { if (wall != null) wall.gameObject.SetActive(true); }
    public void Redo() { if (wall != null) wall.gameObject.SetActive(false); }
}

/// <summary>
/// Remover parede de alvenaria (#17): aponte o controle direito para a parede e segure o botão A
/// pelo tempo de confirmação. Um anel mostra o progresso; soltar antes cancela.
/// Paredes estruturais mostram o aviso de bloqueio. A remoção entra no histórico de desfazer.
/// Criado automaticamente quando a cena tem um User; não precisa colocar na cena.
/// </summary>
public class WallRemover : MonoBehaviour
{
    [Tooltip("Ação de botão. Se ficar vazia, usa o botão primário (A) do controle DIREITO.")]
    public InputActionProperty removeAction;
    [Tooltip("Tempo segurando para confirmar (s)")]
    public float holdTime = 1f;
    public float maxDistance = 10f;
    public Color ringColor = new Color(1f, 0.25f, 0.2f);
    [Tooltip("Cor da parede enquanto o botão está apertado")]
    public Color pendingWallColor = new Color(0.9f, 0.35f, 0.3f);
    [Tooltip("Desliga o pulo do VR Template, que também usa o botão A")]
    public bool disableJump = true;

    private const string WallTag = "Wall";
    private const int RingSegments = 48;
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private User user;
    private InputAction ownAction;
    private Transform pendingWall;
    private float heldFor;
    private bool waitRelease;                  // já removeu/avisou neste aperto: espera soltar
    private LineRenderer ring;
    private MaterialPropertyBlock block;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoCreate()
    {
        if (FindFirstObjectByType<WallRemover>() == null && FindFirstObjectByType<User>() != null)
        {
            new GameObject("WallRemover").AddComponent<WallRemover>();
        }
    }

    void Start()
    {
        if (disableJump) DisableJump();
    }

    // O VR Template pula com o botão A (JumpProvider do XR Interaction Toolkit). O design não usa pulo.
    // Procurado pelo nome do tipo, para não depender da versão do toolkit.
    private static void DisableJump()
    {
        foreach (MonoBehaviour mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
        {
            for (System.Type t = mb.GetType(); t != null && t != typeof(MonoBehaviour); t = t.BaseType)
            {
                if (t.Name == "JumpProvider")
                {
                    mb.enabled = false;
                    break;
                }
            }
        }
    }

    void OnEnable()
    {
        InputAction assigned = removeAction.action;
        if (assigned != null && assigned.bindings.Count > 0)
        {
            assigned.Enable();
        }
        else
        {
            ownAction = new InputAction("Remove Wall", InputActionType.Button);
            ownAction.AddBinding("<XRController>{RightHand}/{PrimaryButton}");
            ownAction.Enable();
        }
    }

    void OnDisable()
    {
        Cancel();
        if (ownAction != null)
        {
            ownAction.Disable();
            ownAction.Dispose();
            ownAction = null;
        }
    }

    void Update()
    {
        if (user == null) user = FindFirstObjectByType<User>();
        if (user == null || user.rightControllerTransform == null) return;

        InputAction action = ownAction ?? removeAction.action;
        bool pressed = action != null && action.IsPressed();

        if (!pressed)
        {
            waitRelease = false;
            Cancel();
            return;
        }
        if (waitRelease || user.IsBusy) return;

        // O que o controle direito está apontando
        Transform controller = user.rightControllerTransform;
        Ray ray = new Ray(controller.position, controller.forward);
        Transform wall = null;
        if (Physics.Raycast(ray, out RaycastHit hit, maxDistance, ~0, QueryTriggerInteraction.Ignore))
        {
            wall = FindWall(hit.collider.transform);
        }
        if (wall == null)
        {
            Cancel();
            return;
        }

        if (WallInfo.TypeOf(wall) == WallInfo.WallType.Estrutural)
        {
            Cancel();
            waitRelease = true;
            XRHaptics.Send(controller, user.lockedHapticAmplitude, user.lockedHapticDuration);
            StatusToast.Show(user.lockedMessage, hit.point + hit.normal * 0.05f, user.lockedLaserColor);
            return;
        }

        if (wall != pendingWall)
        {
            Cancel();
            pendingWall = wall;
            heldFor = 0f;
            SetWallTint(wall, true);
        }

        heldFor += Time.deltaTime;
        DrawRing(hit.point + hit.normal * 0.03f, hit.normal, Mathf.Clamp01(heldFor / holdTime));

        if (heldFor >= holdTime) Remove(wall, hit.point + hit.normal * 0.05f, controller);
    }

    // A parede pode ser o próprio objeto atingido ou um pai (ex.: "Fechamento de vão" > "Parede")
    private static Transform FindWall(Transform t)
    {
        for (; t != null; t = t.parent)
        {
            if (t.CompareTag(WallTag)) return t;
        }
        return null;
    }

    private void Remove(Transform wall, Vector3 messagePoint, Transform controller)
    {
        SetWallTint(wall, false);
        pendingWall = null;
        HideRing();
        waitRelease = true;

        wall.gameObject.SetActive(false);
        UndoManager.Record(new WallRemovedAction(wall));

        XRHaptics.Send(controller, 0.8f, 0.15f);
        StatusToast.Show("Parede removida  (Y desfaz)", messagePoint, ringColor);
    }

    private void Cancel()
    {
        if (pendingWall != null) SetWallTint(pendingWall, false);
        pendingWall = null;
        heldFor = 0f;
        HideRing();
    }

    // Tinge a parede por MaterialPropertyBlock (não altera os materiais)
    private void SetWallTint(Transform wall, bool on)
    {
        if (wall == null) return;
        block ??= new MaterialPropertyBlock();
        block.Clear();
        block.SetColor(BaseColorId, pendingWallColor);
        block.SetColor(ColorId, pendingWallColor);

        foreach (Renderer r in wall.GetComponentsInChildren<Renderer>())
        {
            r.SetPropertyBlock(on ? block : null);
        }
    }

    // Anel de progresso no ponto apontado, deitado na face da parede
    private void DrawRing(Vector3 center, Vector3 normal, float progress)
    {
        if (ring == null)
        {
            var go = new GameObject("Anel de remoção");
            go.layer = 2; // Ignore Raycast
            ring = go.AddComponent<LineRenderer>();
            ring.useWorldSpace = true;
            ring.loop = false;
            ring.material = new Material(Shader.Find("Sprites/Default"));
            ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ring.receiveShadows = false;
        }

        Transform head = Camera.main != null ? Camera.main.transform : null;
        float distance = head != null ? Vector3.Distance(head.position, center) : 2f;
        float radius = Mathf.Clamp(distance * 0.05f, 0.04f, 0.4f);
        ring.startWidth = ring.endWidth = radius * 0.25f;
        ring.startColor = ring.endColor = ringColor;

        Vector3 u = Vector3.Cross(normal, Vector3.up);
        if (u.sqrMagnitude < 1e-4f) u = Vector3.Cross(normal, Vector3.right);
        u.Normalize();
        Vector3 v = Vector3.Cross(normal, u);

        int count = Mathf.Max(2, Mathf.CeilToInt(RingSegments * progress) + 1);
        ring.positionCount = count;
        for (int i = 0; i < count; i++)
        {
            float angle = (i / (float)(count - 1)) * progress * Mathf.PI * 2f;
            ring.SetPosition(i, center + (v * Mathf.Cos(angle) + u * Mathf.Sin(angle)) * radius);
        }
        ring.enabled = true;
    }

    private void HideRing()
    {
        if (ring != null) ring.enabled = false;
    }
}

/// <summary>Vibração no controle (XR Interaction Toolkit 3, com alternativa pela API de dispositivos XR).</summary>
public static class XRHaptics
{
    public static void Send(Transform controller, float amplitude, float duration)
    {
        if (controller != null)
        {
            foreach (MonoBehaviour mb in controller.GetComponentsInParent<MonoBehaviour>(true))
            {
                if (TryInvoke(mb, amplitude, duration)) return;
            }
            foreach (MonoBehaviour mb in controller.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (TryInvoke(mb, amplitude, duration)) return;
            }
        }

        var device = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.RightHand);
        if (device.isValid && device.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
        {
            device.SendHapticImpulse(0, amplitude, duration);
        }
    }

    private static bool TryInvoke(MonoBehaviour mb, float amplitude, float duration)
    {
        if (mb == null || mb.GetType().Name != "HapticImpulsePlayer") return false;
        var method = mb.GetType().GetMethod("SendHapticImpulse", new[] { typeof(float), typeof(float) });
        if (method == null) return false;
        method.Invoke(mb, new object[] { amplitude, duration });
        return true;
    }
}
