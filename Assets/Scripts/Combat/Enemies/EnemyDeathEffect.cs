using UnityEngine;

namespace MyFPS.Combat
{
    /// <summary>
    /// Placeholder death: bursts the enemy into small cubes made of its own material.
    /// Enemy removes the GameObject on death, so the burst lives on its own object and cleans itself up.
    /// Put on the enemy root next to HealthComponent. Remove it once enemies ragdoll.
    /// </summary>
    [RequireComponent(typeof(HealthComponent))]
    public class EnemyDeathEffect : MonoBehaviour
    {
        [Header("Burst")]
        [SerializeField] private int _cubeCount = 60;
        [SerializeField] private Vector2 _cubeSize = new Vector2(0.05f, 0.14f);
        [SerializeField] private Vector2 _speed = new Vector2(1f, 4.5f);
        [SerializeField] private Vector2 _lifetime = new Vector2(0.7f, 1.4f);
        [SerializeField] private float _gravity = 1.5f;

        [Header("Collision")]
        // Layers the cubes bounce off
        [SerializeField] private LayerMask _collisionLayers = ~0;
        [SerializeField, Range(0f, 1f)] private float _bounce = 0.3f;

        private HealthComponent _health;
        private SkinnedMeshRenderer _body;

        private void Awake()
        {
            _health = GetComponent<HealthComponent>();
            _body = GetComponentInChildren<SkinnedMeshRenderer>();
            _health.OnDeath += HandleDeath;
        }

        private void OnDestroy()
        {
            _health.OnDeath -= HandleDeath;
        }

        private void HandleDeath(Vector3 hitPoint, Vector3 hitNormal)
        {
            if (_body == null) return;

            // Built inactive: a ParticleSystem refuses main module changes while it's playing
            var burst = new GameObject($"{name} Death Burst");
            burst.SetActive(false);
            Bounds bounds = _body.bounds;
            burst.transform.position = bounds.center;

            ParticleSystem particles = burst.AddComponent<ParticleSystem>();
            Configure(particles, bounds.size);

            var particleRenderer = burst.GetComponent<ParticleSystemRenderer>();
            particleRenderer.renderMode = ParticleSystemRenderMode.Mesh;
            particleRenderer.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            particleRenderer.sharedMaterial = _body.sharedMaterial;

            burst.SetActive(true);
            particles.Play();
        }

        private void Configure(ParticleSystem particles, Vector3 bodySize)
        {
            ParticleSystem.MainModule main = particles.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 0.1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(_lifetime.x, _lifetime.y);
            main.startSpeed = new ParticleSystem.MinMaxCurve(_speed.x, _speed.y);
            main.startSize = new ParticleSystem.MinMaxCurve(_cubeSize.x, _cubeSize.y);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = _gravity;
            main.maxParticles = _cubeCount;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.stopAction = ParticleSystemStopAction.Destroy;

            ParticleSystem.EmissionModule emission = particles.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)_cubeCount) });

            ParticleSystem.ShapeModule shape = particles.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = bodySize;
            shape.randomDirectionAmount = 1f;

            ParticleSystem.RotationOverLifetimeModule rotation = particles.rotationOverLifetime;
            rotation.enabled = true;
            rotation.separateAxes = true;
            rotation.x = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rotation.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rotation.z = new ParticleSystem.MinMaxCurve(-6f, 6f);

            // Hold full size, then shrink away at the end instead of popping out
            ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 1f), new Keyframe(0.6f, 1f), new Keyframe(1f, 0f)));

            ParticleSystem.CollisionModule collision = particles.collision;
            collision.enabled = true;
            collision.type = ParticleSystemCollisionType.World;
            collision.mode = ParticleSystemCollisionMode.Collision3D;
            collision.collidesWith = _collisionLayers;
            collision.bounce = _bounce;
            collision.dampen = 0.3f;
            collision.lifetimeLoss = 0f;
        }
    }
}
