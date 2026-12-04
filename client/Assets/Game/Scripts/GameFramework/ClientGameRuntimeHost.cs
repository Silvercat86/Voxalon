using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

/// <summary>Instantiates and owns one independently composed client game runtime.</summary>
public sealed class ClientGameRuntimeHost : MonoBehaviour
{
    [SerializeField] private ClientGameDefinition definition;
    private readonly List<IClientGameModule> modules = new List<IClientGameModule>();
    private readonly List<IClientGameModule> initializedModules = new List<IClientGameModule>();
    private readonly List<IClientGameFixedModule> fixedModules = new List<IClientGameFixedModule>();
    private readonly List<Behaviour> deferredModuleCallbacks = new List<Behaviour>();
    private readonly Dictionary<Rigidbody, RigidbodyPauseState> pausedBodies = new Dictionary<Rigidbody, RigidbodyPauseState>();
    private GameObject sourcePrefab;
    private GameObject runtimeRoot;
    private GameObject templateRoot;
    private Scene targetScene;
    private IClientGameApplication application;
    private string runtimeName;
    private ClientGameInputProfile inputProfile;
    private bool modulesEnabled = true;
    private ClientGameCapability capabilities;
    private ClientGameClock runtimeClock;
    private string saveNamespace;
    private bool initialized;
    private bool started;

    public bool IsRunning => started && runtimeRoot != null && runtimeRoot.activeSelf;
    public GameObject RuntimeRoot => runtimeRoot;

    public void Configure(ClientGameDefinition gameDefinition)
    {
        if (runtimeRoot != null || started)
            throw new InvalidOperationException("Configure the client game before the runtime starts");
        definition = gameDefinition;
    }

    private void Start()
    {
        // Supports a host placed directly in a scene as well as a host prepared by GameBootstrap.
        if (initialized || definition == null) return;
        try
        {
            Initialize(gameObject.scene, definition, null);
            Activate();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
            enabled = false;
        }
    }

    private void Update()
    {
        if (!started) return;
        if (runtimeClock != null && runtimeClock.IsPaused) PauseNewRuntimeBodies();
        float deltaSeconds = runtimeClock != null
            ? runtimeClock.ScaleDelta(Time.unscaledDeltaTime)
            : Time.deltaTime;
        for (int i = 0; i < modules.Count; i++)
        {
            IClientGameModule module = modules[i];
            if (runtimeClock != null && runtimeClock.IsPaused &&
                (!(module is IClientGamePausePolicy pausePolicy) || !pausePolicy.TickWhilePaused)) continue;
            if (module is Behaviour behaviour && (!behaviour.enabled || !behaviour.gameObject.activeInHierarchy)) continue;
            module.Tick(deltaSeconds);
        }
    }

    private void FixedUpdate()
    {
        if (!started) return;
        float fixedDeltaSeconds = runtimeClock != null
            ? runtimeClock.ScaleDelta(Time.fixedUnscaledDeltaTime)
            : Time.fixedDeltaTime;
        for (int i = 0; i < fixedModules.Count; i++)
        {
            IClientGameFixedModule fixedModule = fixedModules[i];
            IClientGameModule module = (IClientGameModule)fixedModule;
            if (runtimeClock != null && runtimeClock.IsPaused &&
                (!(module is IClientGamePausePolicy pausePolicy) || !pausePolicy.TickWhilePaused)) continue;
            if (module is Behaviour behaviour && (!behaviour.enabled || !behaviour.gameObject.activeInHierarchy)) continue;
            fixedModule.FixedTick(fixedDeltaSeconds);
        }
    }

    private void OnDestroy() => StopModules();

    public void Initialize(Scene scene, ClientGameDefinition gameDefinition, IClientGameApplication clientApplication)
    {
        if (gameDefinition == null) throw new ArgumentNullException(nameof(gameDefinition));
        Configure(gameDefinition);
        Initialize(scene, gameDefinition.RuntimePrefab, clientApplication, gameDefinition.DisplayName,
            runClientModules: true, capabilities: gameDefinition.RequiredCapabilities,
            saveNamespace: gameDefinition.DisplayName, inputProfile: gameDefinition.InputProfile);
    }

    public void Initialize(Scene scene, GameObject prefab, IClientGameApplication clientApplication = null,
        string runtimeName = null, bool runClientModules = true,
        ClientGameCapability capabilities = ClientGameCapability.None, string saveNamespace = null,
        ClientGameInputProfile inputProfile = null)
    {
        if (initialized) return;
        if (!scene.IsValid() || !scene.isLoaded)
            throw new ArgumentException("A loaded runtime scene is required", nameof(scene));
        if (prefab == null) throw new ArgumentNullException(nameof(prefab));
        targetScene = scene;
        sourcePrefab = prefab;
        application = clientApplication;
        this.runtimeName = runtimeName ?? prefab.name;
        modulesEnabled = runClientModules;
        this.capabilities = capabilities;
        this.saveNamespace = string.IsNullOrWhiteSpace(saveNamespace) ? this.runtimeName : saveNamespace;
        this.inputProfile = inputProfile;
        CreateRuntimeRoot(this.runtimeName);
        initialized = true;
    }

    /// <summary>Compatibility path for old scenes whose runtime objects are still serialized in the scene.</summary>
    public void InitializeLegacyScene(Scene scene)
    {
        if (initialized) return;
        if (!scene.IsValid() || !scene.isLoaded)
            throw new ArgumentException("A loaded runtime scene is required", nameof(scene));
        targetScene = scene;
        runtimeName = "GameplayRuntime";
        modulesEnabled = false;
        GameObject[] sceneRoots = scene.GetRootGameObjects();
        runtimeRoot = CreateRoot("GameplayRuntime");
        foreach (GameObject root in sceneRoots)
        {
            if (root == null || root == gameObject || root.GetComponentInChildren<EventSystem>(true) != null)
                continue;
            root.transform.SetParent(runtimeRoot.transform, true);
        }
        runtimeRoot.SetActive(false);
        templateRoot = Instantiate(runtimeRoot, transform);
        templateRoot.name = "GameplayRuntimeTemplate";
        templateRoot.SetActive(false);
        initialized = true;
    }

    public T Get<T>() where T : Component
        => runtimeRoot != null ? runtimeRoot.GetComponentInChildren<T>(true) : null;

    public void Activate()
    {
        if (!initialized || runtimeRoot == null)
            throw new InvalidOperationException("Client runtime host is not prepared");
        if (started) return;

        try
        {
            if (modulesEnabled)
            {
                CollectModules();
                runtimeClock = new ClientGameClock();
                runtimeClock.PauseChanged += OnRuntimePauseChanged;
                ClientGameAudioService audio = runtimeRoot.GetComponent<ClientGameAudioService>();
                if (audio == null) audio = runtimeRoot.AddComponent<ClientGameAudioService>();
                ClientGameInputService input = runtimeRoot.GetComponent<ClientGameInputService>();
                if (input == null) input = runtimeRoot.AddComponent<ClientGameInputService>();
                input.Initialize(inputProfile);
                foreach (MonoBehaviour component in runtimeRoot.GetComponentsInChildren<MonoBehaviour>(true))
                    if (component is IClientGameInputControl inputControl) inputControl.BindInput(input);
                IClientGameUiBackend ui = FindUiBackend();
                if (ui == null) ui = runtimeRoot.AddComponent<ClientGameUiService>();
                ui.Initialize(new ClientGameUiBackendContext(runtimeRoot.transform, input, input,
                    definition != null ? definition.UiTheme : null));
                ClientGameVisualService visuals = runtimeRoot.GetComponent<ClientGameVisualService>();
                if (visuals == null) visuals = runtimeRoot.AddComponent<ClientGameVisualService>();
                visuals.Initialize(runtimeRoot.transform);
                ClientGameLightingService lighting = runtimeRoot.GetComponent<ClientGameLightingService>();
                if (lighting == null) lighting = runtimeRoot.AddComponent<ClientGameLightingService>();
                lighting.Initialize(runtimeRoot.transform);
                ClientGameResourceScope resources = runtimeRoot.GetComponent<ClientGameResourceScope>();
                if (resources == null) resources = runtimeRoot.AddComponent<ClientGameResourceScope>();
                IClientGameSaveStore saveStore = new PlayerPrefsClientGameSaveStore(saveNamespace);
                input.BindSaveStore(saveStore);
                var builder = new ClientGameModuleBuilder();
                if (application != null) builder.Register<IClientGameApplication>(application);
                builder.Register<IClientGameInputService>(input);
                builder.Register<IClientGameInputGate>(input);
                builder.Register<IClientGameClock>(runtimeClock);
                builder.Register<IClientGameUiNavigationService>(new ClientGameUiNavigationService());
                builder.Register<IClientGameAudioService>(audio);
                builder.Register<IClientGameUiService>(ui);
                if (ui is IClientGameUiWorldService worldUi)
                    builder.Register<IClientGameUiWorldService>(worldUi);
                if (ui is IClientGameUiPrefabService prefabUi)
                    builder.Register<IClientGameUiPrefabService>(prefabUi);
                builder.Register<IClientGameVisualService>(visuals);
                builder.Register<IClientGameLightingService>(lighting);
                builder.Register<IClientGameResourceScope>(resources);
                IClientEntityRegistry entityRegistry = null;
                foreach (IClientGameModule module in modules)
                    if (module is IClientEntityRegistry registry) { entityRegistry = registry; break; }
                if (entityRegistry != null)
                {
                    var targetResolver = new ClientEntityTargetResolver(entityRegistry);
                    targetResolver.RegisterProvider(new PhysicsClientEntityTargetProvider());
                    builder.Register<IClientEntityTargetResolver>(targetResolver);
                    resources.Own(targetResolver);
                    builder.Register<IClientEntityInteractionService>(
                        new ClientEntityInteractionService(entityRegistry));
                }
                if (application is IClientGameModuleServiceProvider serviceProvider)
                    serviceProvider.RegisterModuleServices(builder);
                builder.Register<IClientGameSaveStore>(saveStore);
                DeferModuleUnityCallbacks();
                // Ordinary components initialize now; module callbacks remain deferred
                // until Configure and Initialize have provided their runtime context.
                runtimeRoot.SetActive(true);
                // Publish every capability before any module resolves dependencies.
                foreach (IClientGameModule module in modules) module.Configure(builder);
                ClientGameModuleContext context = builder.Seal(runtimeRoot, capabilities);
                foreach (IClientGameModule module in modules)
                {
                    // Include the current module before calling Initialize so StopModule
                    // can clean up any partial allocations if initialization throws.
                    initializedModules.Add(module);
                    module.Initialize(context);
                }
                RestoreModuleUnityCallbacks();
                foreach (IClientGameModule module in modules) module.StartModule();
            }
            else runtimeRoot.SetActive(true);
            started = true;
        }
        catch (Exception exception)
        {
            StopModules();
            RecreateRuntimeRoot();
            Debug.LogException(exception, this);
            throw;
        }
    }

    public void StopAndPrepareNext()
    {
        if (!initialized) return;
        StopModules();
        RecreateRuntimeRoot();
    }

    private void RecreateRuntimeRoot()
    {
        if (runtimeRoot != null)
        {
            runtimeRoot.SetActive(false);
            Destroy(runtimeRoot);
        }
        runtimeRoot = null;
        runtimeClock = null;
        if (sourcePrefab != null)
            CreateRuntimeRoot(runtimeName ?? (definition != null ? definition.DisplayName : sourcePrefab.name));
        else if (templateRoot != null)
        {
            runtimeRoot = Instantiate(templateRoot, transform);
            runtimeRoot.name = "GameplayRuntime";
            runtimeRoot.SetActive(false);
        }
    }

    private void CreateRuntimeRoot(string runtimeName)
    {
        runtimeRoot = CreateRoot("GameplayRuntime");
        if (sourcePrefab != null)
        {
            GameObject composition = Instantiate(sourcePrefab, runtimeRoot.transform, false);
            composition.name = runtimeName;
        }
        runtimeRoot.SetActive(false);
    }

    private IClientGameUiBackend FindUiBackend()
    {
        IClientGameUiBackend selected = null;
        MonoBehaviour[] components = runtimeRoot.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < components.Length; i++)
        {
            if (components[i] is not IClientGameUiBackend backend) continue;
            if (selected != null)
                throw new InvalidOperationException("A runtime composition can contain only one client UI backend");
            selected = backend;
        }
        return selected;
    }

    private void RestoreUiBackend()
    {
        if (runtimeRoot == null) return;
        MonoBehaviour[] components = runtimeRoot.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < components.Length; i++)
            if (components[i] is IClientGameUiBackend backend)
            {
                backend.RestoreGlobalState();
                return;
            }
    }

    private GameObject CreateRoot(string rootName)
    {
        var root = new GameObject(rootName);
        SceneManager.MoveGameObjectToScene(root, targetScene);
        root.transform.SetParent(transform, false);
        return root;
    }

    private void CollectModules()
    {
        modules.Clear();
        initializedModules.Clear();
        fixedModules.Clear();
        foreach (MonoBehaviour component in runtimeRoot.GetComponentsInChildren<MonoBehaviour>(true))
            if (component != null && component.enabled && IsAuthoredBranchActive(component.transform) &&
                component is IClientGameModule module)
            {
                modules.Add(module);
                if (module is IClientGameFixedModule fixedModule) fixedModules.Add(fixedModule);
            }
        // Stable insertion sorting keeps prefab hierarchy/component order as the
        // deterministic tie-breaker when two modules share a tick order.
        StableSort(modules, GetTickOrder);
        StableSort(fixedModules, GetFixedTickOrder);
    }

    private bool IsAuthoredBranchActive(Transform current)
    {
        Transform root = runtimeRoot != null ? runtimeRoot.transform : null;
        while (current != null && current != root)
        {
            if (!current.gameObject.activeSelf) return false;
            current = current.parent;
        }
        return current == root;
    }

    private static void StableSort<T>(List<T> values, Func<T, int> getOrder)
    {
        for (int i = 1; i < values.Count; i++)
        {
            T current = values[i];
            int currentOrder = getOrder(current);
            int j = i - 1;
            while (j >= 0 && getOrder(values[j]) > currentOrder)
            {
                values[j + 1] = values[j];
                j--;
            }
            values[j + 1] = current;
        }
    }

    private void DeferModuleUnityCallbacks()
    {
        deferredModuleCallbacks.Clear();
        foreach (IClientGameModule module in modules)
        {
            if (!(module is Behaviour behaviour) || !behaviour.enabled) continue;
            behaviour.enabled = false;
            deferredModuleCallbacks.Add(behaviour);
        }
    }

    private void RestoreModuleUnityCallbacks()
    {
        for (int i = 0; i < deferredModuleCallbacks.Count; i++)
            if (deferredModuleCallbacks[i] != null) deferredModuleCallbacks[i].enabled = true;
        deferredModuleCallbacks.Clear();
    }

    private void StopModules()
    {
        for (int i = initializedModules.Count - 1; i >= 0; i--)
        {
            try { initializedModules[i].StopModule(); }
            catch (Exception exception) { Debug.LogException(exception, this); }
        }
        initializedModules.Clear();
        modules.Clear();
        fixedModules.Clear();
        deferredModuleCallbacks.Clear();
        if (runtimeClock != null)
        {
            runtimeClock.PauseChanged -= OnRuntimePauseChanged;
            if (runtimeClock.IsPaused) runtimeClock.SetPaused(false);
        }
        runtimeRoot?.GetComponent<ClientGameAudioService>()?.SetPaused(false);
        RestorePausedBodies();
        RestoreUiBackend();
        runtimeRoot?.GetComponent<ClientGameInputService>()?.Shutdown();
        runtimeRoot?.GetComponent<ClientGameVisualService>()?.RestoreAll();
        runtimeRoot?.GetComponent<ClientGameLightingService>()?.RestoreAll();
        runtimeRoot?.GetComponent<ClientGameResourceScope>()?.DisposeAll();
        started = false;
    }

    private void OnRuntimePauseChanged(bool paused)
    {
        runtimeRoot?.GetComponent<ClientGameAudioService>()?.SetPaused(paused);
        if (paused) PauseNewRuntimeBodies();
        else RestorePausedBodies();
    }

    private void PauseNewRuntimeBodies()
    {
        if (runtimeRoot == null) return;
        Rigidbody[] bodies = runtimeRoot.GetComponentsInChildren<Rigidbody>(true);
        for (int i = 0; i < bodies.Length; i++)
        {
            Rigidbody body = bodies[i];
            if (body == null) continue;
            if (!pausedBodies.ContainsKey(body))
                pausedBodies.Add(body, new RigidbodyPauseState(body));
            if (!body.isKinematic) body.isKinematic = true;
        }
    }

    private void RestorePausedBodies()
    {
        foreach (KeyValuePair<Rigidbody, RigidbodyPauseState> entry in pausedBodies)
        {
            Rigidbody body = entry.Key;
            if (body == null) continue;
            RigidbodyPauseState state = entry.Value;
            body.isKinematic = state.IsKinematic;
            if (!state.IsKinematic)
            {
                body.linearVelocity = state.LinearVelocity;
                body.angularVelocity = state.AngularVelocity;
            }
        }
        pausedBodies.Clear();
    }

    private readonly struct RigidbodyPauseState
    {
        public readonly bool IsKinematic;
        public readonly Vector3 LinearVelocity;
        public readonly Vector3 AngularVelocity;

        public RigidbodyPauseState(Rigidbody body)
        {
            IsKinematic = body.isKinematic;
            LinearVelocity = body.linearVelocity;
            AngularVelocity = body.angularVelocity;
        }
    }

    private static int GetTickOrder(IClientGameModule module)
        => module is IClientGameTickOrder ordered ? ordered.TickOrder : 0;

    private static int GetFixedTickOrder(IClientGameFixedModule module)
        => module is IClientGameFixedTickOrder ordered ? ordered.FixedTickOrder : 0;
}
