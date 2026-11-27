using UnityEngine;
using UnityEngine.Rendering;

[RequireComponent(typeof(ParticleSystem), typeof(Light))]
public sealed class MuzzleEffect : MonoBehaviour
{
    const float FlashSeconds = 0.05f;
    Light pulse;
    ParticleSystem particles;
    Material material;
    int firedFrame;
    float lightTime;

    void Awake()
    {
        pulse = GetComponent<Light>();
        pulse.type = LightType.Point;
        pulse.color = new Color(1f, 0.76f, 0.48f);
        pulse.range = 4f;
        pulse.shadows = LightShadows.None;
        pulse.enabled = false;

        particles = GetComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = particles.main;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Shape;
        main.maxParticles = 24;
        main.loop = false;
        var emission = particles.emission;
        emission.enabled = false;
        var shape = particles.shape;
        shape.enabled = false;
        var size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.5f, 1f, 1.7f));
        var fade = particles.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;
        var renderer = particles.GetComponent<ParticleSystemRenderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        material = CampfireFireEffects.ParticleMaterial(Color.white, additive: false, softSmoke: true);
        if (material != null)
        {
            material.name = "Shot smoke";
            if (material.HasProperty("_SrcBlend")) material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (material.HasProperty("_DstBlend")) material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 0f);
            renderer.sharedMaterial = material;
        }
    }

    public void Play(Vector3 position, Vector3 forward)
    {
        transform.position = position;
        enabled = true;
        firedFrame = Time.frameCount;
        lightTime = FlashSeconds;
        pulse.intensity = 6f;
        pulse.enabled = true;
        particles.Play(false);
        var puff = new ParticleSystem.EmitParams
        {
            position = position,
            velocity = forward * 0.8f,
            startColor = new Color(1f, 0.85f, 0.55f, 0.95f),
            startLifetime = FlashSeconds,
            startSize = 0.24f
        };
        particles.Emit(puff, 1);
        puff.startColor = new Color(0.7f, 0.68f, 0.65f, 0.32f);
        for (int i = 0; i < 4; i++)
        {
            puff.velocity = forward * (0.35f + 0.23f * i) + Vector3.up * (0.32f - 0.04f * i);
            puff.startLifetime = 0.52f - 0.06f * i;
            puff.startSize = 0.18f + 0.045f * i;
            particles.Emit(puff, 1);
        }
    }

    void Update()
    {
        if (Time.frameCount == firedFrame) return;
        lightTime = Mathf.Max(0f, lightTime - Time.deltaTime);
        float t = lightTime / FlashSeconds;
        pulse.intensity = 6f * t * t;
        if (lightTime > 0f) return;
        pulse.enabled = false;
        enabled = false;
    }

    void OnDisable()
    {
        if (pulse != null) pulse.enabled = false;
    }

    void OnDestroy()
    {
        if (material == null) return;
        if (Application.isPlaying) Destroy(material);
        else DestroyImmediate(material);
    }
}
