using UnityEngine;

/// <summary>Common catalog identity for a launchable game, independent of its gameplay model.</summary>
public abstract class GameProductDefinition : ScriptableObject
{
    [SerializeField] private string productId;
    [SerializeField] private string displayName;
    [SerializeField] private GameRuntimePackageDefinition runtimePackage;
    [SerializeField] private GameContentCatalog productContent;

    public virtual string ProductId => string.IsNullOrWhiteSpace(productId) ? name : productId.Trim();
    public virtual string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
    public virtual GameRuntimePackageDefinition RuntimePackage => runtimePackage;
    public virtual GameContentCatalog ProductContent => productContent;
    public virtual string LocalSaveNamespace => GetType().FullName;
    public virtual bool SupportsOnline => false;
    public virtual string ControlsHint(bool touchControls, bool gestures) => null;
}
