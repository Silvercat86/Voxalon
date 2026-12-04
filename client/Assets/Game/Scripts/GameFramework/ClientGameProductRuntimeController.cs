using System;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Owns the lifecycle bridge between a standalone client game and the shared client shell.
/// It is the product runtime's application service, so game modules do not call GameBootstrap.
/// </summary>
public sealed class ClientGameProductRuntimeController : MonoBehaviour, IClientGameApplication,
    IClientGameModuleServiceProvider
{
    private ClientGameRuntimeHost runtimeHost;
    private Action exitToMenu;
    private ClientGameCapability capabilities;
    private IClientGamePlatformServices platformServices;
    private IClientGameCloudPreferences cloudPreferences;

    public ClientGameRuntimeHost RuntimeHost => runtimeHost;
    public bool IsRunning => runtimeHost != null && runtimeHost.IsRunning;

    public void Initialize(Scene scene, GameObject runtimePrefab, string runtimeName,
        ClientGameCapability capabilities, string saveNamespace, Action onExitToMenu,
        ClientGameInputProfile inputProfile = null)
    {
        if (runtimeHost != null) throw new InvalidOperationException("Client product runtime is already initialized");
        if (onExitToMenu == null) throw new ArgumentNullException(nameof(onExitToMenu));

        exitToMenu = onExitToMenu;
        this.capabilities = capabilities;
        runtimeHost = gameObject.AddComponent<ClientGameRuntimeHost>();
        runtimeHost.Initialize(scene, runtimePrefab, this, runtimeName, runClientModules: true,
            capabilities: capabilities, saveNamespace: saveNamespace, inputProfile: inputProfile);
    }

    public void StartGame()
    {
        if (runtimeHost == null) throw new InvalidOperationException("Client product runtime is not initialized");
        runtimeHost.Activate();
    }

    public void StopAndPrepareNext()
    {
        if (runtimeHost == null) return;
        runtimeHost.StopAndPrepareNext();
    }

    public void ExitToMenu() => exitToMenu?.Invoke();

    public void ConfigureModuleServices(IClientGamePlatformServices platform,
        IClientGameCloudPreferences cloud)
    {
        if (IsRunning) throw new InvalidOperationException("Capabilities cannot change while a product is running");
        platformServices = platform;
        cloudPreferences = cloud;
    }

    public void RegisterModuleServices(ClientGameModuleBuilder builder)
    {
        if ((capabilities & ClientGameCapability.PlatformServices) != 0)
        {
            if (platformServices == null)
                throw new InvalidOperationException("The product requires PlatformServices, but the shell did not provide it");
            builder.Register<IClientGamePlatformServices>(platformServices);
        }
        if ((capabilities & ClientGameCapability.CloudPreferences) != 0)
        {
            if (cloudPreferences == null)
                throw new InvalidOperationException("The product requires CloudPreferences, but the shell did not provide it");
            builder.Register<IClientGameCloudPreferences>(cloudPreferences);
        }
    }

    private void OnDestroy()
    {
        exitToMenu = null;
        platformServices = null;
        cloudPreferences = null;
    }
}
