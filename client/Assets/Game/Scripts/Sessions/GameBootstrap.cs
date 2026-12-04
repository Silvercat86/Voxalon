using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public enum ClientEntryProfile
{
    PublicBuild = 0,
    PublicUiLocalServer = 1,
    Development = 2
}

public static class ClientEntryProfileSettings
{
    public const string EditorPreferenceKey = "VOXALON.Portfolio.EditorEntryProfile";

    public static ClientEntryProfile Resolve(bool isEditor, int editorSelection, bool localDockerBuild = false)
    {
        if (!isEditor) return localDockerBuild
            ? ClientEntryProfile.PublicUiLocalServer : ClientEntryProfile.PublicBuild;
        return Enum.IsDefined(typeof(ClientEntryProfile), editorSelection)
            ? (ClientEntryProfile)editorSelection : ClientEntryProfile.PublicBuild;
    }

    public static ClientEntryProfile Current
    {
        get
        {
#if UNITY_EDITOR
            return Resolve(true, UnityEditor.EditorPrefs.GetInt(EditorPreferenceKey, (int)ClientEntryProfile.Development));
#elif VOXALON_LOCAL_DOCKER
            return Resolve(false, 0, true);
#else
            return Resolve(false, 0);
#endif
        }
    }
}

[DefaultExecutionOrder(-10000)]
public sealed class GameBootstrap : MonoBehaviour
{
    public const string FirstLaunchSeenPreferenceKey = "voxalon_first_launch_seen_v1";
    public const string ReplayFirstLaunchEditorKey = "VOXALON.ReplayFirstLaunchOnce";
    private const float MenuServerCheckIntervalSeconds = 45f;
    private const float MenuServerRetryIntervalSeconds = 15f;
    [SerializeField] private GameModeDefinition gameMode;
    private GameProductDefinition selectedProduct;
    private GameModeRuntime modeRuntime;
    public void ConfigureGameMode(GameModeDefinition definition)
    {
        if (bootstrapped || initialized || pendingCloudStart)
            throw new InvalidOperationException("Configure the game mode before bootstrap initialization");
        gameMode = definition;
        selectedProduct = definition;
    }
    private IGameSession ownedSession;
    private PlatformServices platformServices;
    private PlayerInputReader playerInput;
    private World configuredWorld;
    private NetworkManager configuredNetwork;
    private Inventory configuredInventory;
    private Player configuredPlayer;
    private UIController configuredUi;
    private ClientGameRuntimeHost runtimeHost;
    private ClientGameProductRuntimeController clientProductRuntime;
    private ClientGameDefinition selectedClientRuntime;
    private ClientGameCapability clientCapabilities;
    private bool cloudPreferencesEnabled;
    private AppScreenHost startupScreens;
    private StartupMainMenuView startupMenu;
    private GameProductSelectionView startupProductSelection;
    private StartupAccountView startupAccount;
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
    private ServerBrowserView startupServerBrowser;
#endif
    private SettingsView settings;
    private IServerDirectorySource serverDirectorySource;
    private Camera startupCamera;
    private CancellationTokenSource serverDirectoryCancellation;
    private CancellationTokenSource menuServerCheckCancellation;
    private bool directoryRequestRunning;
    private bool menuServerCheckRunning;
    private float nextMenuServerCheckAt;
    private bool bootstrapped;
    private bool initialized;
    private bool platformGameplayActive;
    private bool platformPaused;
    private bool fatalClientErrorRecorded;
    private bool gameReadyNotified;
    private bool publicWebGlEntry;
    private bool localProductEntry;
    private ClientEntryProfile entryProfile;
    private bool pendingFirstLaunchCheck;
    private bool pendingMenuServerCheck;
    private bool pendingCloudStart;
    private bool pendingCloudOnline;
    private ServerDirectoryEntry pendingCloudServer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RegisterSceneBootstrap()
    {
        SceneManager.sceneLoaded -= CreateForLoadedScene;
        SceneManager.sceneLoaded += CreateForLoadedScene;
    }

    // SceneManager.sceneLoaded runs after scene objects receive Awake/OnEnable, but before
    // their Start methods. Gameplay components deliberately require this bootstrap before
    // Start, so AfterSceneLoad is too late in a PlayMode test (and can race in a player build).
    private static void CreateForLoadedScene(Scene scene, LoadSceneMode mode)
    {
        if (!scene.isLoaded || FindInScene<GameBootstrap>(scene) != null)
            return;

        var bootstrapObject = new GameObject(nameof(GameBootstrap));
        SceneManager.MoveGameObjectToScene(bootstrapObject, scene);
        GameBootstrap bootstrap = bootstrapObject.AddComponent<GameBootstrap>();
        GameEntryPoint entryPoint = FindInScene<GameEntryPoint>(scene);
        if (entryPoint != null)
        {
            bootstrap.Initialize(entryPoint, scene, null);
            return;
        }

        // Compatibility path for older scenes that still carry the runtime objects.
        World world = FindInScene<World>(scene);
        if (world == null)
        {
            Destroy(bootstrapObject);
            return;
        }
        bootstrap.ConfigureGameMode(GameProductSettings.Resolve(world.GetComponent<GameModeSelection>()?.Definition));
        bootstrap.Initialize(world, Object.FindAnyObjectByType<NetworkManager>());
    }

    private static T FindInScene<T>(Scene scene) where T : Component
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            T component = root.GetComponentInChildren<T>(true);
            if (component != null)
                return component;
        }

        return null;
    }

    public void Initialize(World world, NetworkManager network)
    {
        if (world == null)
            throw new System.ArgumentNullException(nameof(world));

        InitializeCore(world.gameObject.scene, null, network, world);
    }

    public void Initialize(GameEntryPoint entryPoint, Scene scene, NetworkManager network)
    {
        if (entryPoint == null) throw new System.ArgumentNullException(nameof(entryPoint));
        GameProductSettings settings = GameProductSettings.Load();
        GameProductDefinition product = GameProductSettings.ResolveLaunchProduct(settings, entryPoint.DefaultProduct);
        GameModeDefinition selectedMode = product as GameModeDefinition;
        GameRuntimePackageDefinition package = product != null && product.RuntimePackage != null
            ? product.RuntimePackage
            : entryPoint.DefaultPackage;
        if (package == null || package.RuntimePrefab == null)
            throw new InvalidOperationException("Game entry point needs a runtime package with a prefab");
        if (product != null && !(product is GameModeDefinition) && package.ClientRuntime == null)
            throw new InvalidOperationException("Standalone products need a ClientGameDefinition in their runtime package");
        GameContent.Configure(package.ContentCatalog, product != null ? product.ProductContent : null);
        selectedClientRuntime = package.ClientRuntime;
        clientCapabilities = selectedClientRuntime != null
            ? selectedClientRuntime.RequiredCapabilities
            : ClientGameCapability.None;
        gameMode = selectedMode;
        selectedProduct = product;
        InitializeCore(scene, package.RuntimePrefab, network, null,
            selectedProduct != null ? selectedProduct.DisplayName : package.RuntimePrefab.name);
    }

    private void InitializeCore(Scene scene, GameObject runtimePrefab, NetworkManager network, World expectedWorld,
        string runtimeName = null)
    {
        if (bootstrapped) return;

        bootstrapped = true;
        LocalGameSaveKeys.SelectGame(gameMode);
        configuredNetwork = network;
        if (selectedClientRuntime != null)
        {
            clientProductRuntime = gameObject.AddComponent<ClientGameProductRuntimeController>();
            clientProductRuntime.Initialize(scene, runtimePrefab, runtimeName, clientCapabilities,
                selectedProduct != null ? selectedProduct.LocalSaveNamespace : runtimeName, ReturnToMainMenu,
                selectedClientRuntime.InputProfile);
            runtimeHost = clientProductRuntime.RuntimeHost;
        }
        else
        {
            runtimeHost = gameObject.AddComponent<ClientGameRuntimeHost>();
            if (runtimePrefab != null)
                runtimeHost.Initialize(scene, runtimePrefab, null, runtimeName, runClientModules: false);
            else runtimeHost.InitializeLegacyScene(scene);
        }
        if (selectedClientRuntime == null) CacheRuntimeReferences();
        if (expectedWorld != null && configuredWorld != expectedWorld)
            throw new InvalidOperationException("Legacy scene runtime was not preserved by ClientGameRuntimeHost");
        if (selectedClientRuntime == null)
        {
            if (BlockTextureLibrary.Instance == null)
                throw new System.InvalidOperationException("Voxalon bootstrap requires BlockTextureLibrary");
            BlockRegistry.Init();
            ItemRegistry.Initialize();
        }
        ProductSettings.ConfigureVoxelRuntime(selectedClientRuntime == null);
        cloudPreferencesEnabled = selectedClientRuntime == null ||
            (clientCapabilities & ClientGameCapability.CloudPreferences) != 0;
        if (cloudPreferencesEnabled)
        {
            ClientCloudPreferences.Loaded += OnClientCloudLoaded;
            ClientCloudPreferences.Ready += OnClientCloudReady;
            gameObject.AddComponent<ClientCloudPreferences>().Initialize();
        }
        ProductSettings.Apply();
        MinecraftButtonFactory.SetTouchMode(TouchControlMode.ApplyEditorProfile(
            EditorControlProfileSettings.Current, MobileGameplayControls.DetectInitialTouchMode()));
        entryProfile = ClientEntryProfileSettings.Current;
        publicWebGlEntry = entryProfile != ClientEntryProfile.Development;
        localProductEntry = selectedClientRuntime != null || selectedProduct != null && !selectedProduct.SupportsOnline;
        bool hasPlatformServices = selectedClientRuntime == null ||
            (clientCapabilities & ClientGameCapability.PlatformServices) != 0;
        bool hasServerDirectory = selectedClientRuntime == null;
        bool hasAccount = selectedClientRuntime == null;
        string identityBaseUrl = null;
        if (hasPlatformServices || hasServerDirectory)
        {
            identityBaseUrl = "http://localhost:3100";
            if (hasServerDirectory)
                serverDirectorySource = new HttpServerDirectorySource(identityBaseUrl,
                    includeLocalDevelopmentServer: true, localOnly: true);
        }
        Debug.Log($"Client entry profile: {entryProfile}");

        PlatformLanguageBridge localization = GetComponent<PlatformLanguageBridge>();
        if (localization == null) localization = gameObject.AddComponent<PlatformLanguageBridge>();
        if (hasPlatformServices)
        {
            platformServices = GetComponent<PlatformServices>();
            if (platformServices == null) platformServices = gameObject.AddComponent<PlatformServices>();
            localization.SetPlatformLanguage(platformServices.Language);
            platformServices.LanguageChanged += localization.SetPlatformLanguage;
            configuredNetwork?.ConfigureProductAnalytics(platformServices);
        }
        if (clientProductRuntime != null)
        {
            IClientGamePlatformServices productPlatform =
                (clientCapabilities & ClientGameCapability.PlatformServices) != 0 ? platformServices : null;
            IClientGameCloudPreferences productCloud =
                (clientCapabilities & ClientGameCapability.CloudPreferences) != 0
                    ? new ClientGameCloudPreferences(selectedProduct != null
                        ? selectedProduct.LocalSaveNamespace
                        : selectedClientRuntime.DisplayName)
                    : null;
            clientProductRuntime.ConfigureModuleServices(productPlatform, productCloud);
        }
        EnsureEventSystem();
        CreateStartupCamera();
        startupScreens = gameObject.AddComponent<AppScreenHost>();
        startupScreens.Initialize(transform);
        GameProductCatalog catalog = GameProductSettings.Load()?.Catalog;
        if (catalog != null && catalog.Products.Count > 1)
        {
            if (catalog.Validate(out IReadOnlyList<string> catalogIssues))
            {
                GameProductSelectionView productSelection = gameObject.AddComponent<GameProductSelectionView>();
                productSelection.Initialize(startupScreens, catalog, selectedProduct,
                    SelectRuntimeProductAndReload, ShowMainMenu);
                startupProductSelection = productSelection;
            }
            else
                Debug.LogError("Game product catalog is invalid: " + string.Join("; ", catalogIssues));
        }
        startupMenu = gameObject.AddComponent<StartupMainMenuView>();
        startupMenu.Initialize(startupScreens, () => StartRuntime(false, null), ShowOnlineServers,
            () => settings.OpenFromMenu(ShowMainMenu), ShowAccount, publicWebGlEntry,
            localProductEntry, selectedProduct != null ? selectedProduct.DisplayName :
                selectedClientRuntime != null ? selectedClientRuntime.DisplayName : null,
            startupProductSelection != null ? ShowProductCatalog : null);
        if (hasAccount && serverDirectorySource != null)
        {
            startupAccount = gameObject.AddComponent<StartupAccountView>();
            startupAccount.Initialize(startupScreens, serverDirectorySource, ShowMainMenu);
        }
        if (hasServerDirectory)
        {
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
            startupServerBrowser = gameObject.AddComponent<ServerBrowserView>();
            startupServerBrowser.Initialize(startupScreens, ShowMainMenu);
#endif
        }
        settings = gameObject.AddComponent<SettingsView>();
        settings.ConfigureGame(gameMode, selectedClientRuntime);
        settings.PrepareForMenu();
        ShowMainMenu();
        platformServices?.TrackProductEvent("client_loaded");
        Application.logMessageReceived += OnClientLog;
        if (publicWebGlEntry && !localProductEntry && serverDirectorySource != null && cloudPreferencesEnabled)
        {
            if (ClientCloudPreferences.IsReady)
            {
                if (ConsumeFirstLaunch()) RefreshStartupServerDirectory(true);
            }
            else pendingFirstLaunchCheck = true;
        }
        Debug.Log("Game bootstrap initialized startup menu");
    }

    private static bool ConsumeFirstLaunch()
    {
        bool replay = false;
#if UNITY_EDITOR
        replay = UnityEditor.EditorPrefs.GetBool(ReplayFirstLaunchEditorKey, false);
        UnityEditor.EditorPrefs.DeleteKey(ReplayFirstLaunchEditorKey);
#endif
        bool first = replay || ClientCloudPlayerPrefs.GetInt(FirstLaunchSeenPreferenceKey, 0) == 0 &&
            !ClientCloudPlayerPrefs.HasKey(StartupAccountView.LastServerIdPreferenceKey) &&
            !ClientCloudPlayerPrefs.HasKey("network_guest_player_id");
        ClientCloudPlayerPrefs.SetInt(FirstLaunchSeenPreferenceKey, 1);
        ClientCloudPlayerPrefs.Save();
        ClientCloudPreferences.PreferencesChanged();
        return first;
    }

    private void CacheRuntimeReferences()
    {
        if (selectedClientRuntime != null)
        {
            configuredWorld = null;
            configuredInventory = null;
            configuredPlayer = null;
            configuredUi = null;
            configuredNetwork = runtimeHost.Get<NetworkManager>() ?? configuredNetwork;
            return;
        }
        configuredWorld = runtimeHost.Get<World>();
        configuredNetwork = runtimeHost.Get<NetworkManager>() ?? configuredNetwork;
        configuredInventory = runtimeHost.Get<Inventory>();
        configuredPlayer = runtimeHost.Get<Player>();
        configuredUi = runtimeHost.Get<UIController>();
        if (configuredWorld == null || configuredInventory == null || configuredPlayer == null || configuredUi == null)
            throw new InvalidOperationException("Game runtime package is missing World, Inventory, Player or UIController");
    }

    private static void EnsureEventSystem()
    {
        ClientGameUiEventSystem.Ensure(ConfigureUiInputModule);
    }

    private static void ConfigureUiInputModule(EventSystem eventSystem)
    {
        StandaloneInputModule legacyModule = eventSystem.GetComponent<StandaloneInputModule>();
        if (legacyModule != null)
        {
            legacyModule.enabled = false;
            Destroy(legacyModule);
        }

        InputSystemUIInputModule inputModule = eventSystem.GetComponent<InputSystemUIInputModule>();
        if (inputModule == null) inputModule = eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();
        if (inputModule.actionsAsset == null) inputModule.AssignDefaultActions();
    }

    private void CreateStartupCamera()
    {
        var cameraObject = new GameObject("StartupMenuCamera", typeof(Camera), typeof(AudioListener));
        cameraObject.transform.SetParent(transform, false);
        startupCamera = cameraObject.GetComponent<Camera>();
        startupCamera.clearFlags = CameraClearFlags.SolidColor;
        startupCamera.backgroundColor = new Color(.055f, .075f, .105f, 1f);
        startupCamera.cullingMask = 0;
        startupCamera.depth = -100f;
        startupCamera.allowHDR = false;
        startupCamera.allowMSAA = false;
    }

    private void ShowMainMenu()
    {
        serverDirectoryCancellation?.Cancel();
        startupMenu.SetPlayAvailable(localProductEntry);
        startupMenu.SetServerLoading();
        startupScreens.ShowExclusive(startupMenu.ScreenId);
        CursorLockController.ReleaseGameplayLock();
        nextMenuServerCheckAt = 0f;
    }

    private void ShowProductCatalog()
    {
        if (startupProductSelection == null || startupScreens == null) return;
        startupScreens.ShowExclusive(startupProductSelection.ScreenId);
    }

    private void SelectRuntimeProductAndReload(GameProductDefinition product)
    {
        GameProductSettings settings = GameProductSettings.Load();
        if (settings == null || !GameProductSettings.SelectRuntimeProduct(settings.Catalog, product))
        {
            Debug.LogError("Cannot select a product that is invalid or missing from the configured catalog");
            return;
        }

        Scene activeScene = SceneManager.GetActiveScene();
        if (activeScene.buildIndex >= 0) SceneManager.LoadScene(activeScene.buildIndex);
        else SceneManager.LoadScene(activeScene.name);
    }

    private void ShowOnlineServers()
    {
        if (!startupMenu.PlayAvailable) return;
        if (serverDirectorySource == null)
        {
            startupMenu.SetServerError("Сетевой каталог не подключён к этой игре");
            return;
        }
        platformServices?.BeginAnalyticsAttempt();
        platformServices?.TrackProductEvent("play_clicked");
        if (configuredNetwork == null)
        {
            startupMenu.SetPlayAvailable(false);
            startupMenu.SetServerError("Online-режим недоступен", RetryMenuServerCheck);
            return;
        }
        RefreshStartupServerDirectory();
    }

    private void ShowAccount()
    {
        if (startupAccount == null) return;
        startupScreens.ShowExclusive(startupAccount.ScreenId);
        startupAccount.Open();
    }

    private void RetryMenuServerCheck()
    {
        if (directoryRequestRunning || menuServerCheckRunning) return;
        CheckServersFromMenu();
    }

    private async void RefreshStartupServerDirectory(bool firstLaunch = false)
    {
        if (directoryRequestRunning) return;
        platformServices?.EnsureAnalyticsAttempt();
        directoryRequestRunning = true;
        platformServices?.TrackProductEvent("directory_request_started");
        menuServerCheckCancellation?.Cancel();
        serverDirectoryCancellation?.Cancel();
        serverDirectoryCancellation?.Dispose();
        serverDirectoryCancellation = new CancellationTokenSource();
        CancellationToken token = serverDirectoryCancellation.Token;
        Action retry = () =>
        {
            platformServices?.BeginAnalyticsAttempt();
            RefreshStartupServerDirectory(firstLaunch);
        };
        startupMenu.SetPlayAvailable(false);
        startupMenu.SetServerLoading();
        try
        {
            ServerDirectoryResult result = await serverDirectorySource.GetServersAsync(
                CurrentServerDirectoryRequest(), token);
            if (token.IsCancellationRequested) return;
            if (result == null || !result.IsSuccess)
            {
                platformServices?.TrackProductEvent("directory_request_failed", "request_error");
                startupMenu.SetServerError("Не удалось получить список серверов", retry);
                return;
            }
            List<ServerDirectoryEntry> supported = SupportedServers(result);
            if (!TryResolveLaunchTarget(result, supported, out ServerDirectoryEntry directServer))
            {
                platformServices?.TrackProductEvent("directory_request_failed", "no_compatible_server");
                startupMenu.SetServerError(supported.Count == 0 || result.LaunchMode == ServerDirectoryLaunchMode.Unavailable
                    ? "Для этой версии пока нет доступных серверов" : "Сервер недоступен", retry);
                return;
            }
            platformServices?.TrackProductEvent("directory_request_ok");
            if (firstLaunch && result.LaunchMode == ServerDirectoryLaunchMode.Direct)
            {
                StartRuntime(true, directServer);
                return;
            }
            if (result.LaunchMode == ServerDirectoryLaunchMode.Direct)
            {
                StartRuntime(true, directServer);
                return;
            }
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
            ShowServerSelection(result, supported);
#else
            ShowMainMenu();
#endif
            NotifyGameReadyOnce();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            platformServices?.TrackProductEvent("directory_request_failed", "exception");
            Debug.LogWarning($"Server directory failed: {exception.Message}");
            if (!token.IsCancellationRequested)
                startupMenu.SetServerError("Не удалось получить список серверов", retry);
        }
        finally
        {
            directoryRequestRunning = false;
            nextMenuServerCheckAt = Time.realtimeSinceStartup + MenuServerRetryIntervalSeconds;
        }
    }

    private static List<ServerDirectoryEntry> SupportedServers(ServerDirectoryResult result)
    {
        var supported = new List<ServerDirectoryEntry>();
        if (result?.IsSuccess == true)
            foreach (ServerDirectoryEntry entry in result.Servers)
                if (entry != null && NetworkManager.IsSupportedServerEndpoint(entry.WebSocketUrl))
                    supported.Add(entry);
        return supported;
    }

    private async void CheckServersFromMenu()
    {
        if (cloudPreferencesEnabled && !ClientCloudPreferences.IsReady)
        {
            pendingMenuServerCheck = true;
            startupMenu.SetPlayAvailable(false);
            startupMenu.SetServerLoading();
            return;
        }
        pendingMenuServerCheck = false;
        menuServerCheckRunning = true;
        startupMenu.SetPlayAvailable(false);
        startupMenu.SetServerLoading();
        menuServerCheckCancellation?.Dispose();
        menuServerCheckCancellation = new CancellationTokenSource();
        CancellationToken token = menuServerCheckCancellation.Token;
        try
        {
            ServerDirectoryResult result = await serverDirectorySource.GetServersAsync(
                CurrentServerDirectoryRequest(), token);
            if (token.IsCancellationRequested) return;
            if (result == null || !result.IsSuccess)
            {
                Debug.LogWarning("Menu server directory check failed");
                startupMenu.SetServerError("Не удалось получить список серверов", RetryMenuServerCheck);
                return;
            }
            List<ServerDirectoryEntry> supported = SupportedServers(result);
            if (token.IsCancellationRequested || !startupMenu.Root.activeInHierarchy) return;
            if (!TryResolveLaunchTarget(result, supported, out _))
            {
                startupMenu.SetServerError(supported.Count == 0 || result.LaunchMode == ServerDirectoryLaunchMode.Unavailable
                    ? "Для этой версии пока нет доступных серверов" : "Сервер недоступен",
                    RetryMenuServerCheck);
                return;
            }
            if (configuredNetwork == null)
            {
                startupMenu.SetServerError("Online-режим недоступен", RetryMenuServerCheck);
                return;
            }
            startupMenu.SetServerError(string.Empty);
            startupMenu.SetPlayAvailable(true);
            NotifyGameReadyOnce();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            Debug.LogWarning($"Menu server check failed: {exception.Message}");
            if (!token.IsCancellationRequested)
                startupMenu.SetServerError("Не удалось получить список серверов", RetryMenuServerCheck);
        }
        finally
        {
            menuServerCheckRunning = false;
            nextMenuServerCheckAt = Time.realtimeSinceStartup + (startupMenu.PlayAvailable
                ? MenuServerCheckIntervalSeconds : MenuServerRetryIntervalSeconds);
        }
    }

    private ServerDirectoryRequest CurrentServerDirectoryRequest() => new ServerDirectoryRequest(
        ServerCompatibility.ClientVersion,
        ClientCloudPlayerPrefs.GetString(StartupAccountView.LastServerIdPreferenceKey, string.Empty));

    private static bool TryResolveLaunchTarget(ServerDirectoryResult result,
        IReadOnlyList<ServerDirectoryEntry> supported, out ServerDirectoryEntry directServer)
    {
        directServer = null;
        if (result == null || !result.IsSuccess || supported == null || supported.Count == 0 ||
            result.LaunchMode == ServerDirectoryLaunchMode.Unavailable) return false;
        if (result.LaunchMode == ServerDirectoryLaunchMode.Direct)
        {
            foreach (ServerDirectoryEntry entry in supported)
                if (entry.Id == result.DirectServerId) { directServer = entry; return true; }
            return false;
        }
        if (result.ServerSelectorWindow == null) return true; // Older directory during a rolling update.
        foreach (ServerUiPrimitive primitive in result.ServerSelectorWindow.Primitives)
            if (primitive.Kind == "button" && primitive.ActionId == "identity.connect" && primitive.Enabled &&
                FindServer(supported, primitive.Selection) != null) return true;
        return false;
    }

#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
    private void ShowServerSelection(ServerDirectoryResult result, IReadOnlyList<ServerDirectoryEntry> servers)
    {
        startupScreens.ShowExclusive(startupServerBrowser.ScreenId);
        if (result.ServerSelectorWindow != null)
            startupServerBrowser.ShowServerUi(ServerCompatibility.ClientVersion, result.ServerSelectorWindow,
                result.UiState, servers, serverDirectorySource,
                server => StartRuntime(true, server), ShowMainMenu);
        else
            startupServerBrowser.ShowServers(ServerCompatibility.ClientVersion, servers,
                server => StartRuntime(true, server));
    }
#endif

    private static ServerDirectoryEntry FindServer(IReadOnlyList<ServerDirectoryEntry> servers, string id)
    {
        if (servers == null) return null;
        foreach (ServerDirectoryEntry server in servers)
            if (server != null && server.Id == id) return server;
        return null;
    }

    private void Update()
    {
        if (platformGameplayActive) modeRuntime?.Tick(Time.deltaTime);
        if (!localProductEntry && !initialized && startupMenu?.Root != null && startupMenu.Root.activeInHierarchy &&
            !directoryRequestRunning &&
            !menuServerCheckRunning && Time.realtimeSinceStartup >= nextMenuServerCheckAt)
            CheckServersFromMenu();
    }

    private void OnClientLog(string condition, string stackTrace, LogType type)
    {
        if (fatalClientErrorRecorded || type != LogType.Exception) return;
        fatalClientErrorRecorded = true;
        platformServices?.TrackProductEvent("fatal_client_error");
    }

    private void StartRuntime(bool useOnlineSession, ServerDirectoryEntry selectedServer)
    {
        if (initialized) return;
        if (selectedClientRuntime != null && useOnlineSession)
            throw new InvalidOperationException("Client module runtimes currently support local sessions only");
        if (useOnlineSession && gameMode != null && !gameMode.SupportsOnline)
            throw new InvalidOperationException("This game mode does not support the existing online server");
        if (cloudPreferencesEnabled && !ClientCloudPreferences.IsReady)
        {
            pendingCloudStart = true;
            pendingCloudOnline = useOnlineSession;
            pendingCloudServer = selectedServer;
            return;
        }
        if (selectedClientRuntime != null)
        {
            StartClientRuntime();
            return;
        }
        if (useOnlineSession && (configuredNetwork == null || selectedServer == null ||
            !configuredNetwork.ConfigureServerEndpoint(selectedServer.WebSocketUrl, selectedServer.Id,
                selectedServer.SessionApiUrl, selectedServer.ClusterId)))
        {
            startupScreens.ShowExclusive(startupMenu.ScreenId);
            startupMenu.SetServerError("Сервер передал некорректный адрес",
                () => RefreshStartupServerDirectory());
            return;
        }
        if (useOnlineSession)
        {
            ClientCloudPlayerPrefs.SetString(StartupAccountView.LastServerIdPreferenceKey, selectedServer.Id);
            ClientCloudPlayerPrefs.Save();
            ClientCloudPreferences.PreferencesChanged();
        }
        modeRuntime = gameMode != null ? gameMode.CreateRuntime() : new VoxalonGameModeRuntime();
        if (modeRuntime == null) throw new InvalidOperationException("Mode must create a runtime");
        LocalGameServices localServices = null;
        try
        {
            if (!useOnlineSession)
            {
                var builder = new LocalGameServicesBuilder();
                modeRuntime.ConfigureLocalServices(builder);
                localServices = builder.Build();
            }
        }
        catch
        {
            modeRuntime.Dispose();
            modeRuntime = null;
            throw;
        }
        initialized = true;
        menuServerCheckCancellation?.Cancel();
        serverDirectoryCancellation?.Cancel();
        if (startupScreens?.SystemLayer != null)
            startupScreens.SystemLayer.gameObject.SetActive(false);
        if (startupCamera != null)
            startupCamera.gameObject.SetActive(false);
        runtimeHost.Activate();
        CacheRuntimeReferences();

        World world = configuredWorld;
        NetworkManager network = configuredNetwork;
        Inventory inventory = configuredInventory;
        Player player = configuredPlayer;
        UIController ui = configuredUi;
        bool sharedSurvival = gameMode == null || gameMode.UsesSharedSurvivalGameplay;
        world.ConfigureSessionMode(useOnlineSession);
        if (!useOnlineSession) modeRuntime.PrepareWorld(world);
        OnlineGameSession onlineSession = useOnlineSession
            ? new OnlineGameSession(network, world, platformServices)
            : null;
        ownedSession = onlineSession != null ? onlineSession : new OfflineGameSession(world, services: localServices);
        GameSession.Set(ownedSession);
        inventory.Initialize(ownedSession);
        inventory.LoadInventory();
        if (ownedSession is OfflineGameSession offlineSession)
        {
            if (sharedSurvival)
            {
                offlineSession.EnsureStarterLoadout();
                inventory.SaveInventory();
                OfflineFurnaceTickDriver furnaceDriver = world.GetComponent<OfflineFurnaceTickDriver>();
                if (furnaceDriver == null) furnaceDriver = world.gameObject.AddComponent<OfflineFurnaceTickDriver>();
                furnaceDriver.Initialize(offlineSession);
            }
        }
        world.ConfigureInventory(inventory);
        HeldItemView heldItemView = inventory.GetComponent<HeldItemView>();
        if (heldItemView != null) heldItemView.Initialize(inventory, player);
        InventorySelectionInput selectionInput = inventory.GetComponent<InventorySelectionInput>();
        if (selectionInput == null) selectionInput = inventory.gameObject.AddComponent<InventorySelectionInput>();
        selectionInput.Initialize(inventory);
        Crafting crafting = Object.FindAnyObjectByType<Crafting>();
        if (crafting == null) crafting = inventory.gameObject.AddComponent<Crafting>();
        if (sharedSurvival) crafting.Initialize(inventory, ownedSession, useServerCatalog: useOnlineSession);
        else crafting.enabled = false;
        if (useOnlineSession) network.ConfigureCrafting(crafting);
        world.InitializeRuntime(ownedSession as IChunkSource);
        world.SetViewDistance(ProductSettings.ViewDistance);
        ProductSettings.ViewDistanceChanged += world.SetViewDistance;

        network?.ConfigureLocalPlayer(player);
        player.Initialize(world, inventory);
        ui.Initialize(world, player, inventory);
        if (!sharedSurvival)
        {
            ui.SetArcadePresentation(true);
            player.GetComponent<PlayerPresentation>()?.SetSurvivalHudVisible(false);
            player.GetComponent<PlayerHealthController>()?.SetLocalInvulnerable(true);
            player.GetComponent<PlayerActionInput>().enabled = false;
            selectionInput.enabled = false;
        }
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
        FirstSessionOnboardingView tutorial = ui.GetComponent<FirstSessionOnboardingView>();
        if (sharedSurvival)
        {
            if (tutorial == null) tutorial = ui.gameObject.AddComponent<FirstSessionOnboardingView>();
            if (useOnlineSession) tutorial.Initialize(network, inventory, player, ui, ui.InputCoordinator);
            else tutorial.InitializeOffline(inventory, player, ui, ui.InputCoordinator);
        }
#endif
        AppScreenHost screenHost = ui.GetComponent<AppScreenHost>();
        if (screenHost == null) screenHost = ui.gameObject.AddComponent<AppScreenHost>();
        screenHost.Initialize(ui.transform);
        AppFlowController appFlow = ui.GetComponent<AppFlowController>();
        if (appFlow == null) appFlow = ui.gameObject.AddComponent<AppFlowController>();
        if (useOnlineSession)
        {
            ConnectionStatusView connectionStatus = network.GetComponent<ConnectionStatusView>();
            if (connectionStatus == null) connectionStatus = network.gameObject.AddComponent<ConnectionStatusView>();
            connectionStatus.Initialize(network, screenHost, ReturnToMainMenu);
            appFlow.InitializeSelectedOnline(network, screenHost, ui.InputCoordinator, connectionStatus,
                () => onlineSession.Start());
        }
        else appFlow.InitializeOffline(screenHost, ui.InputCoordinator);
        playerInput = player.InputReader;
        if (platformServices != null) platformServices.PauseChanged += OnPlatformPauseChanged;
        if (useOnlineSession)
        {
            playerInput.SetSessionReady(network.IsSessionReady);
            network.SessionReadyChanged += OnSessionReadyChanged;
        }
        else
            playerInput.SetSessionReady(true);
        PlayerHealthController health = player.GetComponent<PlayerHealthController>();
        DeathRespawnView deathView = ui.GetComponent<DeathRespawnView>();
        if (deathView == null) deathView = ui.gameObject.AddComponent<DeathRespawnView>();
        deathView.Initialize(health, ui.InputCoordinator);
        settings.Initialize(() => player.IsDead, ui.Hud, ui.InputCoordinator, ReturnToMainMenu);
        MobileGameplayControls mobile = ui.GetComponent<MobileGameplayControls>();
        if (mobile == null) mobile = ui.gameObject.AddComponent<MobileGameplayControls>();
        mobile.Initialize(player);
        BlockTargetingController targeting = player.GetComponent<BlockTargetingController>();
        if (targeting == null)
            targeting = player.gameObject.AddComponent<BlockTargetingController>();
        targeting.Initialize(world, player.transform, Camera.main.transform, inventory,
            player.BlockOutlineMaterial, player.BlockOutlineTexture, player.BlockBreakTextures,
            player.Reach);
        targeting.BindRegionEvents(useOnlineSession ? network : null);
        BlockBreakController breakController = player.GetComponent<BlockBreakController>();
        if (breakController == null)
            breakController = player.gameObject.AddComponent<BlockBreakController>();
        if (sharedSurvival)
        {
            breakController.Initialize(world, inventory, ownedSession, targeting, player);
            player.ConfigureBreakAnimation(breakController);
        }
        else breakController.enabled = false;
        BlockInteractor interactor = player.GetComponent<BlockInteractor>();
        if (interactor == null)
            interactor = player.gameObject.AddComponent<BlockInteractor>();
        if (sharedSurvival) interactor.Initialize(world, inventory, ownedSession, player, breakController, targeting);
        else interactor.enabled = false;
        BlockInteractionInput interactionInput = player.GetComponent<BlockInteractionInput>();
        if (interactionInput == null)
            interactionInput = player.gameObject.AddComponent<BlockInteractionInput>();
        FoodUseController food = player.GetComponent<FoodUseController>();
        if (food == null) food = player.gameObject.AddComponent<FoodUseController>();
        if (sharedSurvival)
        {
            food.Initialize(ownedSession, ownedSession.Inventory, player.GetComponent<PlayerPresentation>());
            interactionInput.Initialize(interactor, breakController, player.InputReader, food);
        }
        else
        {
            food.enabled = false;
            interactionInput.enabled = false;
        }
        if (useOnlineSession)
        {
            NetworkDropPresenter drops = world.GetComponent<NetworkDropPresenter>();
            if (drops == null) drops = world.gameObject.AddComponent<NetworkDropPresenter>();
            drops.Initialize(world, ownedSession);
            NetworkDynamitePresenter dynamite = world.GetComponent<NetworkDynamitePresenter>();
            if (dynamite == null) dynamite = world.gameObject.AddComponent<NetworkDynamitePresenter>();
            dynamite.Initialize(network);
            WorldDisplayView displayView = world.GetComponent<WorldDisplayView>();
            if (displayView == null) displayView = world.gameObject.AddComponent<WorldDisplayView>();
            displayView.Initialize(network);
            RemotePlayerManager remotePlayers = network.GetComponent<RemotePlayerManager>();
            if (remotePlayers == null)
                remotePlayers = network.gameObject.AddComponent<RemotePlayerManager>();
            remotePlayers.Initialize(ownedSession,
                world.DirtBlock != null ? world.DirtBlock.GetComponent<MeshRenderer>()?.sharedMaterial : null);
            interactor.ConfigureRemotePlayers(remotePlayers);
            player.ConfigureCombat(ownedSession, remotePlayers);
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
            ChatPlayerListView chat = network.GetComponent<ChatPlayerListView>();
            if (chat == null) chat = network.gameObject.AddComponent<ChatPlayerListView>();
            chat.Initialize(network, () => player.IsDead, ui.Hud, ui.InputCoordinator);
            ServerEventUiView eventView = network.GetComponent<ServerEventUiView>();
            if (eventView == null) eventView = network.gameObject.AddComponent<ServerEventUiView>();
            eventView.Initialize(network, ui.Hud, player.transform);
#endif
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
            OnlineAdController onlineAds = network.GetComponent<OnlineAdController>();
            if (onlineAds == null) onlineAds = network.gameObject.AddComponent<OnlineAdController>();
            onlineAds.Initialize(network, platformServices, ui);
#endif
        }
        else
        {
            if (sharedSurvival)
            {
                OfflineDynamitePresenter dynamite = world.GetComponent<OfflineDynamitePresenter>();
                if (dynamite == null) dynamite = world.gameObject.AddComponent<OfflineDynamitePresenter>();
                dynamite.Initialize((OfflineGameSession)ownedSession);
            }
            player.ConfigureCombat(ownedSession, null);
        }
        network?.GetComponent<ClientPerformanceDiagnostics>()?.MarkGameplayBootstrapReady();
        if (useOnlineSession) appFlow.BeginSelectedOnlineSession();
        else ownedSession.Start();
        modeRuntime.Start(new GameModeContext(world, player, inventory, ui, ownedSession));
        UpdatePlatformGameplayActive(useOnlineSession ? network.IsSessionReady : true);
        if (!useOnlineSession || network.IsSessionReady) NotifyGameReadyOnce();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (sharedSurvival)
        {
            RewardedAdTestInput rewardedAdTest = player.GetComponent<RewardedAdTestInput>();
            if (rewardedAdTest == null) rewardedAdTest = player.gameObject.AddComponent<RewardedAdTestInput>();
            rewardedAdTest.Initialize(platformServices, playerInput
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
                , useOnlineSession ? network.GetComponent<OnlineAdController>() : null
#endif
            );
        }
#endif
        if (!useOnlineSession && sharedSurvival)
        {
            OfflineInterstitialAdScheduler offlineAds = world.GetComponent<OfflineInterstitialAdScheduler>();
            if (offlineAds == null) offlineAds = world.gameObject.AddComponent<OfflineInterstitialAdScheduler>();
            offlineAds.Initialize(platformServices);
        }

        Debug.Log($"Game bootstrap initialized {(useOnlineSession ? "online" : "offline")} session");
    }

    private void StartClientRuntime()
    {
        if (initialized) return;
        menuServerCheckCancellation?.Cancel();
        serverDirectoryCancellation?.Cancel();
        if (startupScreens?.SystemLayer != null)
            startupScreens.SystemLayer.gameObject.SetActive(false);
        if (startupCamera != null)
            startupCamera.gameObject.SetActive(false);
        try
        {
            clientProductRuntime.StartGame();
        }
        catch
        {
            if (startupScreens?.SystemLayer != null)
                startupScreens.SystemLayer.gameObject.SetActive(true);
            if (startupCamera != null)
                startupCamera.gameObject.SetActive(true);
            ShowMainMenu();
            throw;
        }
        initialized = true;
        if (platformServices != null) platformServices.PauseChanged += OnPlatformPauseChanged;
        UpdatePlatformGameplayActive(true);
        NotifyGameReadyOnce();
        Debug.Log($"Game bootstrap initialized client runtime '{selectedClientRuntime.DisplayName}'");
    }

    public void ReturnToMainMenu()
    {
        if (!initialized) return;
        TearDownRuntime();
        if (clientProductRuntime != null)
            clientProductRuntime.StopAndPrepareNext();
        else
            runtimeHost.StopAndPrepareNext();
        if (selectedClientRuntime == null) CacheRuntimeReferences();
        if (startupScreens?.SystemLayer != null)
            startupScreens.SystemLayer.gameObject.SetActive(true);
        if (startupCamera != null)
            startupCamera.gameObject.SetActive(true);
        ShowMainMenu();
        Debug.Log("Client runtime stopped; returned to startup menu");
    }

    // Preserved for existing test/tool integrations; standalone modules use the product controller.
    public void ExitToMenu() => ReturnToMainMenu();

    private void TearDownRuntime()
    {
        if (!initialized) return;
        if (platformServices != null) platformServices.PauseChanged -= OnPlatformPauseChanged;
        if (ownedSession is OnlineGameSession && configuredNetwork != null)
            configuredNetwork.SessionReadyChanged -= OnSessionReadyChanged;
        if (configuredWorld != null)
            ProductSettings.ViewDistanceChanged -= configuredWorld.SetViewDistance;
        UpdatePlatformGameplayActive(false);
        settings?.UnbindRuntime();
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
        configuredUi?.GetComponent<FirstSessionOnboardingView>()?.UnbindRuntime();
#endif
        modeRuntime?.Dispose();
        modeRuntime = null;
        if (object.ReferenceEquals(GameSession.Current, ownedSession)) GameSession.Clear();
        else ownedSession?.Dispose();
        ownedSession = null;
        playerInput = null;
        initialized = false;
    }

    private void OnDestroy()
    {
        if (cloudPreferencesEnabled)
        {
            ClientCloudPreferences.Loaded -= OnClientCloudLoaded;
            ClientCloudPreferences.Ready -= OnClientCloudReady;
        }
        Application.logMessageReceived -= OnClientLog;
        PlatformLanguageBridge localization = GetComponent<PlatformLanguageBridge>();
        if (platformServices != null && localization != null)
            platformServices.LanguageChanged -= localization.SetPlatformLanguage;
        serverDirectoryCancellation?.Cancel();
        serverDirectoryCancellation?.Dispose();
        menuServerCheckCancellation?.Cancel();
        menuServerCheckCancellation?.Dispose();
        TearDownRuntime();
    }

    private void OnClientCloudLoaded()
    {
        GetComponent<SelfHostedProductAnalytics>()?.RestoreFromCloud();
    }

    private void OnClientCloudReady()
    {
        if (pendingCloudStart)
        {
            pendingCloudStart = false;
            pendingFirstLaunchCheck = false;
            StartRuntime(pendingCloudOnline, pendingCloudServer);
            pendingCloudServer = null;
        }
        else if (pendingFirstLaunchCheck)
        {
            pendingFirstLaunchCheck = false;
            if (publicWebGlEntry && ConsumeFirstLaunch())
            {
                pendingMenuServerCheck = false;
                RefreshStartupServerDirectory(true);
            }
            else if (pendingMenuServerCheck) CheckServersFromMenu();
        }
        else if (pendingMenuServerCheck) CheckServersFromMenu();
    }

    private void OnPlatformPauseChanged(bool paused)
    {
        platformPaused = paused;
        playerInput?.SetPlatformPaused(paused);
        UpdatePlatformGameplayActive(ownedSession is not OnlineGameSession ||
            (configuredNetwork?.IsSessionReady ?? false));
    }

    private void OnSessionReadyChanged(bool ready)
    {
        if (ready && ownedSession is OnlineGameSession)
            configuredWorld?.ResynchronizeActiveOnlineChunks();
        playerInput?.SetSessionReady(ready);
        UpdatePlatformGameplayActive(ready);
        if (ready && ownedSession is OnlineGameSession) NotifyGameReadyOnce();
    }

    private void NotifyGameReadyOnce()
    {
        if (gameReadyNotified) return;
        gameReadyNotified = true;
        platformServices?.NotifyGameReady();
    }

    private void UpdatePlatformGameplayActive(bool gameplayUsable)
    {
        bool next = PlatformGameplayLifecycle.ShouldBeActive(initialized, gameplayUsable, platformPaused);
        if (platformGameplayActive == next)
            return;
        platformGameplayActive = next;
        platformServices?.SetGameplayActive(next);
    }
}

public static class PlatformGameplayLifecycle
{
    public static bool ShouldBeActive(bool bootstrapComplete, bool sessionUsable, bool paused) =>
        bootstrapComplete && sessionUsable && !paused;
}

public sealed class NetworkDynamitePresenter : MonoBehaviour
{
    private readonly Dictionary<uint, GameObject> entities = new Dictionary<uint, GameObject>();
    private NetworkManager network;

    public void Initialize(NetworkManager source)
    {
        if (network != null) return;
        network = source ?? throw new ArgumentNullException(nameof(source));
        network.DynamiteStateReceived += OnState;
        network.DynamiteExplodedReceived += OnExploded;
        network.SessionInterrupted += Clear;
    }

    private void OnState(JsonWelcomePayload state)
    {
        if (state == null || state.dynamiteId == 0) return;
        if (!entities.TryGetValue(state.dynamiteId, out GameObject view))
        {
            view = DynamiteBlockVisual.Create(transform, "Dynamite " + state.dynamiteId);
            entities.Add(state.dynamiteId, view);
        }
        view.transform.position = new Vector3(state.positionX, state.positionY, state.positionZ);
        float duration = state.fuseDurationMs > 0d ? Mathf.Clamp((float)(state.fuseDurationMs / 1000d), .1f, 30f) : 3f;
        double receivedAt = state.serverTime > 0d ? state.serverTime : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        float remaining = Mathf.Clamp((float)((state.fuseAt - receivedAt) / 1000d), 0f, duration);
        view.GetComponent<DynamiteFlash>().Configure(duration, duration - remaining);
    }

    private void OnExploded(JsonWelcomePayload state)
    {
        if (state == null || !entities.TryGetValue(state.dynamiteId, out GameObject view)) return;
        entities.Remove(state.dynamiteId);
        if (view != null) Destroy(view);
    }

    private void Clear()
    {
        foreach (GameObject view in entities.Values)
            if (view != null) Destroy(view);
        entities.Clear();
    }

    private void OnDestroy()
    {
        if (network == null) return;
        network.DynamiteStateReceived -= OnState;
        network.DynamiteExplodedReceived -= OnExploded;
        network.SessionInterrupted -= Clear;
        Clear();
    }
}

public static class DynamiteBlockVisual
{
    public static GameObject Create(Transform parent, string name)
    {
        GameObject view = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer), typeof(BlockObject));
        view.transform.SetParent(parent, false);
        view.GetComponent<BlockObject>().Block = Items.Dynamite;
        World world = parent.GetComponent<World>();
        MeshRenderer renderer = view.GetComponent<MeshRenderer>();
        if (world != null) renderer.sharedMaterial = world.Material;
        BlockDisplayMeshBuilder.Build(view, Items.Dynamite);
        view.AddComponent<DynamiteFlash>();
        return view;
    }
}

public sealed class DynamiteFlash : MonoBehaviour
{
    private static readonly int FlashId = Shader.PropertyToID("_DynamiteFlash");
    private float fuseSeconds = 3f;
    private const float StartFlashHz = 1.8f;
    private const float EndFlashHz = 3.5f;
    private MeshRenderer meshRenderer;
    private MaterialPropertyBlock properties;
    private float startedAt;
    private float lastStrength = -1f;

    private void Awake()
    {
        meshRenderer = GetComponent<MeshRenderer>();
        properties = new MaterialPropertyBlock();
        meshRenderer.GetPropertyBlock(properties);
        startedAt = Time.realtimeSinceStartup;
    }

    public void Configure(float duration, float elapsed)
    {
        fuseSeconds = Mathf.Max(.1f, duration);
        startedAt = Time.realtimeSinceStartup - Mathf.Clamp(elapsed, 0f, fuseSeconds);
    }

    private void Update()
    {
        float elapsed = Mathf.Max(0f, Time.realtimeSinceStartup - startedAt);
        float progress = Mathf.Clamp01(elapsed / fuseSeconds);
        float acceleratingTime = Mathf.Min(elapsed, fuseSeconds);
        float phase = StartFlashHz * acceleratingTime +
            .5f * (EndFlashHz - StartFlashHz) * acceleratingTime * acceleratingTime / fuseSeconds +
            EndFlashHz * Mathf.Max(0f, elapsed - fuseSeconds);
        float strength = Mathf.Repeat(phase, 1f) < .45f
            ? Mathf.Lerp(.55f, .9f, progress) : 0f;
        if (Mathf.Approximately(strength, lastStrength)) return;
        lastStrength = strength;
        properties.SetFloat(FlashId, strength);
        meshRenderer.SetPropertyBlock(properties);
    }
}

public sealed class OfflineDynamitePresenter : MonoBehaviour
{
    private readonly Dictionary<Vector3Int, GameObject> entities = new Dictionary<Vector3Int, GameObject>();
    private readonly Dictionary<Vector3Int, float> fuseEnds = new Dictionary<Vector3Int, float>();
    private OfflineGameSession session;

    public void Initialize(OfflineGameSession source)
    {
        if (session != null) return;
        session = source ?? throw new ArgumentNullException(nameof(source));
        session.DynamitePlaced += OnPlaced;
    }

    private void OnPlaced(BlockPosition position)
    {
        Vector3Int cell = position.ToVector3Int();
        GameObject view = DynamiteBlockVisual.Create(transform, "Dynamite");
        view.transform.position = (Vector3)cell + Vector3.one * .5f;
        entities[cell] = view;
        fuseEnds[cell] = Time.realtimeSinceStartup + 3f;
    }

    private void Update()
    {
        if (fuseEnds.Count == 0) return;
        var elapsed = new List<Vector3Int>();
        foreach (KeyValuePair<Vector3Int, float> entry in fuseEnds)
            if (Time.realtimeSinceStartup >= entry.Value) elapsed.Add(entry.Key);
        foreach (Vector3Int cell in elapsed)
        {
            fuseEnds.Remove(cell);
            if (entities.TryGetValue(cell, out GameObject view)) Destroy(view);
            entities.Remove(cell);
            session.DetonateDynamite(new BlockPosition(cell.x, cell.y, cell.z));
        }
    }

    private void OnDestroy()
    {
        if (session != null) session.DynamitePlaced -= OnPlaced;
        foreach (GameObject view in entities.Values)
            if (view != null) Destroy(view);
        entities.Clear();
        fuseEnds.Clear();
    }
}
