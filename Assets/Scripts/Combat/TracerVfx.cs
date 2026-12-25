using System.Collections.Generic;
using UnityEngine;
using AugmentedFPS.Core;

namespace AugmentedFPS.Combat
{
    /// <summary>
    /// Lightweight procedural tracer beam and impact/ricochet/explosion flashes.
    /// </summary>
    public class TracerVfx : MonoBehaviour
    {
        private LineRenderer lr;
        private float lifetime;
        private float elapsed;
        private Color baseColor;
        private float startWidth;

        private static Material cachedLineMat;
        private static Material cachedSparkMat;

        private static Material GetLineMaterial()
        {
            if (cachedLineMat == null)
            {
                Shader s = GamePalette.FindSafeShader("Sprites/Default");
                cachedLineMat = new Material(s);
            }
            return cachedLineMat;
        }

        private static Material GetSparkMaterial()
        {
            if (cachedSparkMat == null)
            {
                Shader s = GamePalette.FindSafeShader("Unlit/Color");
                cachedSparkMat = new Material(s);
            }
            return cachedSparkMat;
        }

        public static void SpawnTracer(List<Vector3> points, Color color, float width = 0.032f, float duration = 0.16f)
        {
            if (points == null || points.Count < 2) return;

            GameObject go = new GameObject("TracerBeam");
            TracerVfx vfx = go.AddComponent<TracerVfx>();
            LineRenderer line = go.AddComponent<LineRenderer>();
            line.material = GetLineMaterial();
            line.positionCount = points.Count;
            line.SetPositions(points.ToArray());
            line.startWidth = width;
            line.endWidth = width * 0.65f;
            line.numCornerVertices = 2;
            line.numCapVertices = 2;
            line.useWorldSpace = true;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.startColor = color;
            line.endColor = color;

            vfx.lr = line;
            vfx.baseColor = color;
            vfx.startWidth = width;
            vfx.lifetime = duration;
        }

        public static void SpawnSparkBurst(Vector3 pos, Vector3 normal, Color color, int count = 6, float scale = 0.07f)
        {
            for (int i = 0; i < count; i++)
            {
                GameObject spark = GameObject.CreatePrimitive(PrimitiveType.Cube);
                spark.name = "ImpactSpark";
                Object.Destroy(spark.GetComponent<Collider>());
                spark.transform.position = pos + normal * 0.03f;
                spark.transform.localScale = Vector3.one * scale;

                Renderer r = spark.GetComponent<Renderer>();
                Material m = new Material(GetSparkMaterial());
                m.color = color;
                r.material = m;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                SparkMover mover = spark.AddComponent<SparkMover>();
                Vector3 dir = Vector3.Slerp(normal, Random.onUnitSphere, 0.55f).normalized;
                mover.velocity = dir * Random.Range(3.5f, 8.5f);
                mover.lifetime = Random.Range(0.14f, 0.28f);
            }
        }

        public static void SpawnExplosionRing(Vector3 pos, float radius)
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "ExplosionVFX";
            Object.Destroy(sphere.GetComponent<Collider>());
            sphere.transform.position = pos;
            sphere.transform.localScale = Vector3.one * 0.3f;

            Renderer r = sphere.GetComponent<Renderer>();
            Material m = new Material(GamePalette.FindSafeShader("Sprites/Default"));
            m.color = new Color(GamePalette.Accent.r, GamePalette.Accent.g, GamePalette.Accent.b, 0.65f);
            r.material = m;

            ExplosionExpander exp = sphere.AddComponent<ExplosionExpander>();
            exp.targetScale = radius * 1.85f;
            exp.duration = 0.24f;

            SpawnSparkBurst(pos, Vector3.up, GamePalette.AccentBright, 12, 0.11f);
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            float u = Mathf.Clamp01(elapsed / lifetime);
            if (lr != null)
            {
                Color c = baseColor;
                c.a = 1f - u;
                lr.startColor = c;
                lr.endColor = new Color(c.r, c.g, c.b, c.a * 0.5f);
                lr.startWidth = startWidth * (1f - u * 0.7f);
                lr.endWidth = startWidth * 0.5f * (1f - u * 0.7f);
            }
            if (elapsed >= lifetime)
                Destroy(gameObject);
        }
    }

    public class SparkMover : MonoBehaviour
    {
        public Vector3 velocity;
        public float lifetime = 0.2f;
        private float elapsed;
        private Vector3 initScale;

        private void Start() => initScale = transform.localScale;

        private void Update()
        {
            elapsed += Time.deltaTime;
            velocity += Vector3.down * (14f * Time.deltaTime);
            transform.position += velocity * Time.deltaTime;
            float u = Mathf.Clamp01(elapsed / lifetime);
            transform.localScale = initScale * (1f - u);
            if (elapsed >= lifetime) Destroy(gameObject);
        }
    }

    public class ExplosionExpander : MonoBehaviour
    {
        public float targetScale = 4f;
        public float duration = 0.24f;
        private float elapsed;
        private Renderer rend;

        private void Start() => rend = GetComponent<Renderer>();

        private void Update()
        {
            elapsed += Time.deltaTime;
            float u = Mathf.Clamp01(elapsed / duration);
            float e = Ease.OutCubic(u);
            transform.localScale = Vector3.one * Mathf.Lerp(0.3f, targetScale, e);
            if (rend != null)
            {
                Color c = rend.material.color;
                c.a = Mathf.Lerp(0.65f, 0f, u);
                rend.material.color = c;
            }
            if (elapsed >= duration) Destroy(gameObject);
        }
    }
}
