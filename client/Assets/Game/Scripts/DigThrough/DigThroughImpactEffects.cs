#if UNITY_EDITOR || CLIENT_GAME_DIGTHROUGH
using System.Collections.Generic;
using UnityEngine;

/// <summary>Short, world-space block chips and a textured block pulse for accepted Dig Through hits.</summary>
public sealed class DigThroughImpactEffects : MonoBehaviour
{
    private const float PulseDuration = .22f;
    private const int MaxPulses = 24;
    private sealed class BlockPulse
    {
        public GameObject Copy;
        public Mesh Mesh;
        public Vector3 Center;
        public Vector3 Normal;
        public Vector3 LocalImpact;
        public Items Block;
        public bool PeakEmitted;
        public float StartedAt;
    }

    private readonly List<BlockPulse> pulses = new List<BlockPulse>();
    private ParticleSystem particles;
    private Material particleMaterial;
    private Material blockMaterial;
    private World world;
    private Material crackMaterial;
    private Texture2D[] crackTextures;

    public void Initialize(World targetWorld, Material blockCrackMaterial, Texture2D[] blockCrackTextures)
    {
        world = targetWorld;
        blockMaterial = targetWorld.Material;
        crackMaterial = blockCrackMaterial;
        crackTextures = blockCrackTextures;
        if (particles != null) return;
        var root = new GameObject("DigThroughImpactParticles", typeof(ParticleSystem));
        root.transform.SetParent(transform, false);
        particles = root.GetComponent<ParticleSystem>();
        var main = particles.main;
        main.playOnAwake = false;
        // Keep the emitter alive; automatic emission is off and hits emit bounded bursts.
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = .45f;
        main.startSpeed = 0f;
        main.startSize = .08f;
        main.gravityModifier = .35f;
        main.maxParticles = 384;
        var emission = particles.emission;
        emission.enabled = false;
        var shape = particles.shape;
        shape.enabled = false;
        ParticleSystemRenderer renderer = root.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        Shader shader = Shader.Find("Sprites/Default");
        if (shader != null)
        {
            particleMaterial = new Material(shader);
            renderer.sharedMaterial = particleMaterial;
        }
        particles.Play();
    }

    public void EmitImpact(Vector3 point, Vector3 normal, Items block, bool destroyed)
    {
        EmitChips(point, normal, block, destroyed ? 22 : 7, destroyed, 1f);
    }

    private void EmitChips(Vector3 point, Vector3 normal, Items block, int count,
        bool destroyed, float scale)
    {
        if (particles == null) return;
        if (normal.sqrMagnitude < .01f) normal = Vector3.up;
        normal.Normalize();
        Color color = BlockColor(block);
        for (int i = 0; i < count; i++)
        {
            Vector3 scatter = Random.insideUnitSphere;
            float inward = Vector3.Dot(scatter, normal);
            if (inward < 0f) scatter -= 2f * inward * normal;
            var chip = new ParticleSystem.EmitParams
            {
                position = point + scatter * (destroyed ? .16f : .06f) * scale + normal * .035f,
                velocity = (normal * .9f + scatter + Vector3.up * .35f) *
                    Random.Range(destroyed ? 1.5f : .65f, destroyed ? 2.8f : 1.35f) * scale,
                startColor = Color.Lerp(color, Color.white, Random.Range(0f, .28f)),
                startSize = Random.Range(destroyed ? .055f : .035f,
                    destroyed ? .13f : .085f) * scale,
                startLifetime = Random.Range(.22f, destroyed ? .65f : .38f)
            };
            particles.Emit(chip, 1);
        }
    }

    public void EmitBlockPulse(Vector3Int cell, Vector3 point, Vector3 normal,
        Items block, float damageProgress)
    {
        if (blockMaterial == null)
        {
            EmitImpact(point, normal, block, false);
            return;
        }
        if (pulses.Count >= MaxPulses) RemovePulse(0);
        if (normal.sqrMagnitude < .01f) normal = Vector3.back;
        normal.Normalize();

        var copy = new GameObject("DigThroughImpactBlock", typeof(MeshFilter), typeof(MeshRenderer));
        if (!BlockDisplayMeshBuilder.Build(copy, block))
        {
            Destroy(copy);
            EmitImpact(point, normal, block, false);
            return;
        }
        MeshRenderer renderer = copy.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = blockMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        Mesh mesh = copy.GetComponent<MeshFilter>().sharedMesh;
        world.GetChunkFromVector3(cell)?.ApplyBlockVertexLighting(mesh, cell, block);
        AddCrackOverlay(copy, mesh, damageProgress);
        Vector3 center = cell + Vector3.one * .5f;
        copy.transform.position = center + normal * .025f;
        copy.transform.localScale = Vector3.one * 1.015f;
        var pulse = new BlockPulse
        {
            Copy = copy,
            Mesh = mesh,
            Center = center,
            Normal = normal,
            LocalImpact = point - center,
            Block = block,
            StartedAt = Time.time
        };
        pulses.Add(pulse);
        EmitChips(ImpactPoint(pulse, 1.015f, 0f), normal, block,
            4, false, 1.015f);
    }

    private void AddCrackOverlay(GameObject copy, Mesh mesh, float progress)
    {
        if (crackMaterial == null || crackTextures == null || crackTextures.Length == 0) return;
        int stage = Mathf.Clamp(Mathf.FloorToInt(progress * 10f), 0, crackTextures.Length - 1);
        Texture2D texture = crackTextures[stage];
        if (texture == null) return;
        var overlay = new GameObject("DigThroughImpactCracks", typeof(MeshFilter), typeof(MeshRenderer));
        overlay.transform.SetParent(copy.transform, false);
        overlay.transform.localScale = Vector3.one * 1.025f;
        overlay.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = overlay.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = crackMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        var properties = new MaterialPropertyBlock();
        properties.SetTexture(Shader.PropertyToID("_MainTex"), texture);
        renderer.SetPropertyBlock(properties);
    }

    private static Vector3 ImpactPoint(BlockPulse pulse, float scale, float swell) =>
        pulse.Center + pulse.Normal * (.025f + .025f * swell) +
        pulse.LocalImpact * scale + pulse.Normal * .02f;

    private void Update()
    {
        for (int i = pulses.Count - 1; i >= 0; i--)
        {
            BlockPulse pulse = pulses[i];
            if (pulse.Copy == null) { pulses.RemoveAt(i); continue; }
            float progress = (Time.time - pulse.StartedAt) / PulseDuration;
            if (progress >= 1f) { RemovePulse(i); continue; }
            float swell = Mathf.Sin(Mathf.PI * Mathf.Clamp01(progress));
            pulse.Copy.transform.position = pulse.Center + pulse.Normal * (.025f + .025f * swell);
            float scale = 1.015f + .105f * swell;
            pulse.Copy.transform.localScale = Vector3.one * scale;
            if (!pulse.PeakEmitted && progress >= .5f)
            {
                pulse.PeakEmitted = true;
                EmitChips(ImpactPoint(pulse, scale, swell), pulse.Normal, pulse.Block,
                    7, false, scale);
            }
        }
    }

    private void RemovePulse(int index)
    {
        BlockPulse pulse = pulses[index];
        pulses.RemoveAt(index);
        if (pulse.Copy != null) Destroy(pulse.Copy);
        if (pulse.Mesh != null) Destroy(pulse.Mesh);
    }

    private static Color BlockColor(Items block) => block switch
    {
        Items.CoalOre => new Color(.33f, .34f, .37f),
        Items.IronOre => new Color(.76f, .59f, .45f),
        Items.GoldOre => new Color(1f, .76f, .25f),
        Items.DiamondOre => new Color(.3f, .9f, .94f),
        Items.DiamondBlock => new Color(.25f, .85f, 1f),
        Items.Glass => new Color(.68f, .91f, 1f),
        Items.Obsidian => new Color(.32f, .23f, .43f),
        Items.StoneBricks => new Color(.55f, .57f, .62f),
        _ => new Color(.58f, .6f, .64f),
    };

    private void OnDestroy()
    {
        while (pulses.Count > 0) RemovePulse(pulses.Count - 1);
        if (particles != null) Destroy(particles.gameObject);
        if (particleMaterial != null) Destroy(particleMaterial);
    }
}
#endif
