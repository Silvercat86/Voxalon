using System;
using System.Collections.Generic;
using UnityEngine;

public interface IClientGameModule
{
    // Configure must only publish dependencies. Initialize may allocate resources;
    // StopModule is called for every module whose Initialize began, including failures.
    void Configure(ClientGameModuleBuilder builder);
    void Initialize(ClientGameModuleContext context);
    void StartModule();
    void Tick(float deltaSeconds);
    void StopModule();
}

/// <summary>Optional ordering for modules whose frame work depends on another module.</summary>
public interface IClientGameTickOrder
{
    int TickOrder { get; }
}

/// <summary>Opt-in fixed-step work for physics and other deterministic simulation tasks.</summary>
public interface IClientGameFixedModule
{
    void FixedTick(float fixedDeltaSeconds);
}

public interface IClientGameFixedTickOrder
{
    int FixedTickOrder { get; }
}

/// <summary>Application services available to a runtime without depending on a game shell.</summary>
public interface IClientGameApplication
{
    void ExitToMenu();
}

/// <summary>Optional bridge for application capabilities selected by a standalone game.</summary>
public interface IClientGameModuleServiceProvider
{
    void RegisterModuleServices(ClientGameModuleBuilder builder);
}

/// <summary>Small typed service registry used to compose optional game capabilities.</summary>
public sealed class ClientGameModuleBuilder
{
    private readonly Dictionary<Type, object> services = new Dictionary<Type, object>();
    private bool sealedRegistry;

    public void Register<T>(T service) where T : class
    {
        if (sealedRegistry) throw new InvalidOperationException("Game module registration is closed");
        if (service == null) throw new ArgumentNullException(nameof(service));
        Type key = typeof(T);
        if (services.ContainsKey(key)) throw new InvalidOperationException($"Capability {key.Name} is already registered");
        services.Add(key, service);
    }

    internal bool TryGet<T>(out T service) where T : class
    {
        if (services.TryGetValue(typeof(T), out object value) && value is T typed)
        {
            service = typed;
            return true;
        }
        service = null;
        return false;
    }

    internal ClientGameModuleContext Seal(GameObject runtimeRoot,
        ClientGameCapability capabilities = ClientGameCapability.None)
    {
        sealedRegistry = true;
        return new ClientGameModuleContext(runtimeRoot, services, capabilities);
    }
}

public sealed class ClientGameModuleContext
{
    private readonly IReadOnlyDictionary<Type, object> services;
    public GameObject RuntimeRoot { get; }
    public ClientGameCapability Capabilities { get; }

    internal ClientGameModuleContext(GameObject runtimeRoot, IReadOnlyDictionary<Type, object> services,
        ClientGameCapability capabilities)
    {
        RuntimeRoot = runtimeRoot;
        this.services = services;
        Capabilities = capabilities;
    }

    public bool HasCapability(ClientGameCapability capability) => (Capabilities & capability) == capability;

    public bool TryGet<T>(out T service) where T : class
    {
        if (services.TryGetValue(typeof(T), out object value) && value is T typed)
        {
            service = typed;
            return true;
        }
        service = null;
        return false;
    }

    public T Require<T>() where T : class
    {
        if (TryGet(out T service)) return service;
        throw new InvalidOperationException($"Required game capability {typeof(T).Name} was not registered");
    }
}

public abstract class ClientGameModuleBehaviour : MonoBehaviour, IClientGameModule
{
    public virtual void Configure(ClientGameModuleBuilder builder) { }
    public virtual void Initialize(ClientGameModuleContext context) { }
    public virtual void StartModule() { }
    public virtual void Tick(float deltaSeconds) { }
    public virtual void StopModule() { }
}

/// <summary>Runs the modules found in one game prefab; dependencies are explicit capabilities.</summary>
