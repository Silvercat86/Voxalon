using UnityEngine;

/// <summary>Voxel-client overlay assembled by the shared Unity UI service at runtime.</summary>
public sealed class VoxelGameplayOverlayView : MonoBehaviour
{
    private IClientGameUiLayer layer;
    private IClientGameUiText positionLabel;
    private Transform player;

    public void Initialize(Transform owner, Transform playerTransform)
    {
        if (layer != null) return;
        player = playerTransform != null ? playerTransform : throw new System.ArgumentNullException(nameof(playerTransform));
        ClientGameUiService ui = GetComponent<ClientGameUiService>();
        if (ui == null) ui = gameObject.AddComponent<ClientGameUiService>();
        ui.Initialize(owner);
        layer = ui.CreateLayerHandle("VoxelGameplayOverlay", 115);

        var crosshair = new ClientGameUiPanelOptions
        {
            AnchorMin = new Vector2(.5f, .5f),
            AnchorMax = new Vector2(.5f, .5f),
            Pivot = new Vector2(.5f, .5f),
            Color = Color.white,
            RaycastTarget = false
        };
        crosshair.Size = new Vector2(4f, 50f);
        ui.CreatePanel(layer.Root, "CrosshairVertical", crosshair);
        crosshair.Size = new Vector2(50f, 4f);
        ui.CreatePanel(layer.Root, "CrosshairHorizontal", crosshair);

        positionLabel = ui.CreateText(layer.Root, "Position", string.Empty,
            new ClientGameUiTextOptions
            {
                AnchorMin = new Vector2(1f, 0f),
                AnchorMax = new Vector2(1f, 0f),
                Pivot = new Vector2(1f, 0f),
                AnchoredPosition = new Vector2(-10f, 4f),
                Size = new Vector2(354f, 72f),
                FontSize = 40f,
                Color = Color.white,
                Alignment = ClientGameUiTextAlignment.Right,
                RaycastTarget = false
            });
        UpdatePosition();
    }

    private void Update() => UpdatePosition();

    private void UpdatePosition()
    {
        if (player != null && positionLabel != null)
            positionLabel.Text = "Position: " + player.position.ToString("F2");
    }

    private void OnDestroy()
    {
        layer?.Dispose();
        layer = null;
        positionLabel = null;
        player = null;
    }
}
