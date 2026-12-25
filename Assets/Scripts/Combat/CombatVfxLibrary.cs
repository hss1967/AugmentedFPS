using UnityEngine;

namespace AugmentedFPS.Combat
{
    public enum ImpactSurfaceType
    {
        Concrete,
        Metal,
        Wood,
        SoftBody
    }

    /// <summary>
    /// Bridges Jean Moreno's WarFX prefabs (Muzzle Flashes, Surface Bullet Impacts + Bullet Hole Decals,
    /// and Military Explosions) into BallisticsEngine and WeaponController, with safe fallback to TracerVfx.
    /// </summary>
    public class CombatVfxLibrary : MonoBehaviour
    {
        public static CombatVfxLibrary Instance { get; private set; }

        [Header("WarFX Muzzle Flash Prefabs (FPS)")]
        public GameObject[] muzzleFlashPrefabs;

        [Header("WarFX Surface Impact + Bullet Hole Prefabs")]
        public GameObject impactConcretePrefab;
        public GameObject impactMetalPrefab;
        public GameObject impactWoodPrefab;
        public GameObject impactSoftBodyPrefab;

        [Header("WarFX Explosion Prefab")]
        public GameObject explosionPrefab;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        public static ImpactSurfaceType ClassifySurface(Collider col)
        {
            if (col == null) return ImpactSurfaceType.Concrete;
            if (col.GetComponent<Hitbox>() != null) return ImpactSurfaceType.SoftBody;

            string n = col.gameObject.name.ToLowerInvariant();
            Transform p = col.transform.parent;
            string pn = p != null ? p.name.ToLowerInvariant() : string.Empty;

            if (n.Contains("crate") || n.Contains("wood") || pn.Contains("crate") || pn.Contains("wood"))
                return ImpactSurfaceType.Wood;

            if (n.Contains("ricochet") || n.Contains("plate") || n.Contains("barrel") || n.Contains("cover_") ||
                n.Contains("ammo") || n.Contains("metal") || n.Contains("trim") || n.Contains("beam") ||
                pn.Contains("ricochet") || pn.Contains("barrel") || pn.Contains("ammo"))
                return ImpactSurfaceType.Metal;

            return ImpactSurfaceType.Concrete;
        }

        public void SpawnSurfaceImpact(Vector3 point, Vector3 normal, ImpactSurfaceType surface, bool isRicochet = false)
        {
            GameObject prefab = null;
            switch (surface)
            {
                case ImpactSurfaceType.Metal: prefab = impactMetalPrefab; break;
                case ImpactSurfaceType.Wood: prefab = impactWoodPrefab; break;
                case ImpactSurfaceType.SoftBody: prefab = impactSoftBodyPrefab; break;
                default: prefab = impactConcretePrefab; break;
            }

            if (isRicochet && impactMetalPrefab != null)
                prefab = impactMetalPrefab;

            if (prefab == null) return;

            Quaternion rot = Quaternion.LookRotation(normal.sqrMagnitude > 0.001f ? normal : Vector3.up);
            GameObject vfx = Instantiate(prefab, point + normal * 0.015f, rot);
            if (isRicochet)
                vfx.transform.localScale = Vector3.one * 1.25f;

            // Safety cleanup in case any sub-emitter doesn't self-destruct
            Destroy(vfx, 14f);
        }

        public void SpawnExplosion(Vector3 position, float radius)
        {
            if (explosionPrefab == null) return;
            GameObject exp = Instantiate(explosionPrefab, position, Quaternion.identity);
            float scale = Mathf.Clamp(radius * 0.42f, 0.8f, 2.2f);
            exp.transform.localScale = Vector3.one * scale;
            Destroy(exp, 6f);
        }

        public void SpawnWorldMuzzleFlash(Vector3 position, Vector3 forward, float scale = 0.55f)
        {
            if (muzzleFlashPrefabs == null || muzzleFlashPrefabs.Length == 0) return;
            GameObject prefab = muzzleFlashPrefabs[Random.Range(0, muzzleFlashPrefabs.Length)];
            if (prefab == null) return;

            GameObject go = Instantiate(prefab, position, Quaternion.LookRotation(forward));
            go.transform.localScale = Vector3.one * scale;
            StripFlickerAndAutoDestruct(go, destroyLights: false);
            ConfigureOneShotParticles(go);
            Destroy(go, 0.12f);
        }

        public GameObject AttachViewModelMuzzleFlash(Transform muzzleParent, float scale = 0.28f)
        {
            if (muzzleParent == null || muzzleFlashPrefabs == null || muzzleFlashPrefabs.Length == 0)
                return null;

            GameObject prefab = muzzleFlashPrefabs[0];
            if (prefab == null) return null;

            GameObject go = Instantiate(prefab, muzzleParent, false);
            go.name = "WarFX_MuzzleFlash";
            go.transform.localPosition = new Vector3(0f, 0f, 0.04f);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one * scale;

            // Remove WarFX's infinite WFX_LightFlicker & redundant Light (WeaponController drives its own crisp 42ms flash Light)
            StripFlickerAndAutoDestruct(go, destroyLights: true);

            // Disable looping, playOnAwake & continuous emission so each shot emits strictly ONE crisp muzzle flash
            ParticleSystem[] systems = go.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                // Stop BEFORE mutating main.duration to prevent Unity's "Setting duration while playing" warning
                systems[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

                var main = systems[i].main;
                main.loop = false;
                main.playOnAwake = false;
                main.duration = 0.05f;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.032f, 0.048f);

                var emission = systems[i].emission;
                emission.enabled = false;
                emission.rateOverTime = 0f;
                emission.rateOverDistance = 0f;
            }

            return go;
        }

        private static void StripFlickerAndAutoDestruct(GameObject root, bool destroyLights)
        {
            // Destroy WFX_LightFlicker / CFX_AutoDestructShuriken / CFX_LightIntensityFade before their Start() coroutines run
            MonoBehaviour[] behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] == null) continue;
                string typeName = behaviours[i].GetType().Name;
                if (typeName == "WFX_LightFlicker" || typeName == "CFX_AutoDestructShuriken" || typeName == "CFX_LightIntensityFade")
                {
                    behaviours[i].enabled = false;
                    Destroy(behaviours[i]);
                }
            }

            if (destroyLights)
            {
                Light[] lights = root.GetComponentsInChildren<Light>(true);
                for (int i = 0; i < lights.Length; i++)
                {
                    lights[i].enabled = false;
                    Destroy(lights[i]);
                }
            }
        }

        public static void TriggerMuzzleBurst(GameObject flashRoot)
        {
            if (flashRoot == null) return;
            flashRoot.transform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
            ParticleSystem[] systems = flashRoot.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                systems[i].Clear(false);
                // Strictly emit 1 single flash per shot (2 micro-sparks on spark layer) — never re-emits or flickers!
                int count = systems[i].gameObject.name.ToLowerInvariant().Contains("spark") ? 2 : 1;
                systems[i].Emit(count);
            }
        }

        private static void ConfigureOneShotParticles(GameObject root)
        {
            ParticleSystem[] systems = root.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                var main = systems[i].main;
                main.loop = false;
                main.playOnAwake = false;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.035f, 0.055f);
                var emission = systems[i].emission;
                emission.enabled = false;
                systems[i].Clear(false);
                systems[i].Emit(1);
            }
        }
    }
}
