using System.Collections.Generic;
using UnityEngine;
using AugmentedFPS.Combat;

namespace AugmentedFPS.Core
{
    /// <summary>
    /// Procedural PCM audio synthesizer so every gunshot, ricochet, hitmarker, slide,
    /// UI click, and round sting has crisp, distinct audio with zero external asset dependency.
    /// </summary>
    public class GameAudio : MonoBehaviour
    {
        public static GameAudio Instance { get; private set; }

        [Range(0f, 1f)] public float sfxVolume = 0.8f;
        [Range(0f, 1f)] public float ambientVolume = 0.35f;

        [Header("Real Recorded CC0 Firearm Audio (Optional - falls back to synth)")]
        public AudioClip realShotAR;
        public AudioClip realShotSMG;
        public AudioClip realShotSG;
        public AudioClip realShotLMG;
        public AudioClip realShotDMR;
        public AudioClip realShotSR;
        public AudioClip realReloadRifle;
        public AudioClip realReloadShotgun;
        public AudioClip realReloadSniper;
        public AudioClip realExplosion;

        [Header("Custom Hitmarker & Combat SFX (Shapeforms / SoundBits - auto-wired)")]
        public AudioClip customHitmarkerClip;
        public AudioClip customHeadshotClip;
        public AudioClip customKillClip;
        public AudioClip[] realRicochetClips;
        public AudioClip realSlideClip;
        public AudioClip realUiClickClip;
        public AudioClip realCountdownClip;
        public AudioClip realRoundWinClip;
        public AudioClip realRoundLoseClip;
        public AudioClip realAmbientLoop;
        public AudioClip realWeaponEquipClip;

        [Header("Footsteps - Essentials (Walk / Run / Land)")]
        public AudioClip[] footstepWalkClips;
        public AudioClip[] footstepRunClips;
        public AudioClip[] footstepLandClips;

        private const int SampleRate = 44100;

        private AudioSource uiSource;
        private AudioSource hitmarkerSource;
        private AudioSource ambientSource;
        private readonly Dictionary<WeaponCategory, AudioClip> gunshotClips = new Dictionary<WeaponCategory, AudioClip>();
        private AudioClip hitmarkerClip;
        private AudioClip headshotClip;
        private AudioClip killClip;
        private AudioClip ricochetClip;
        private AudioClip explosionClip;
        private AudioClip reloadClip;
        private AudioClip slideClip;
        private AudioClip uiClickClip;
        private AudioClip countdownTickClip;
        private AudioClip roundWinClip;
        private AudioClip roundLoseClip;
        private AudioClip ambientClip;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            uiSource = gameObject.AddComponent<AudioSource>();
            uiSource.playOnAwake = false;
            uiSource.spatialBlend = 0f;

            hitmarkerSource = gameObject.AddComponent<AudioSource>();
            hitmarkerSource.playOnAwake = false;
            hitmarkerSource.spatialBlend = 0f;

            ambientSource = gameObject.AddComponent<AudioSource>();
            ambientSource.playOnAwake = false;
            ambientSource.loop = true;
            ambientSource.spatialBlend = 0f;

            BuildAllClips();

            GameSettings.EnsureLoaded();
            sfxVolume = GameSettings.SfxVolume;
            ambientVolume = GameSettings.AmbientVolume;
            GameSettings.OnChanged += SyncFromSettings;

            ambientSource.clip = ambientClip;
            ambientSource.volume = ambientVolume * 0.25f;
            ambientSource.Play();
        }

        private void OnDestroy()
        {
            GameSettings.OnChanged -= SyncFromSettings;
        }

        private void SyncFromSettings()
        {
            SetSfxVolume(GameSettings.SfxVolume);
            SetAmbientVolume(GameSettings.AmbientVolume);
        }

        public void SetSfxVolume(float value)
        {
            sfxVolume = Mathf.Clamp01(value);
        }

        public void SetAmbientVolume(float value)
        {
            ambientVolume = Mathf.Clamp01(value);
            if (ambientSource != null)
                ambientSource.volume = ambientVolume * 0.25f;
        }

        public void PlayGunshot(WeaponCategory category, Vector3 worldPos, bool isLocalPlayer)
        {
            if (!gunshotClips.TryGetValue(category, out AudioClip clip)) return;
            float pitch = Random.Range(0.94f, 1.06f);
            float vol = (isLocalPlayer ? 0.65f : 0.55f) * sfxVolume;
            if (isLocalPlayer)
            {
                uiSource.pitch = pitch;
                uiSource.PlayOneShot(clip, vol);
                uiSource.pitch = 1f;
            }
            else
            {
                Play3D(clip, worldPos, vol, pitch, 4f, 40f);
            }
        }

        public void PlayRicochet(Vector3 worldPos)
        {
            AudioClip clip = (realRicochetClips != null && realRicochetClips.Length > 0)
                ? realRicochetClips[Random.Range(0, realRicochetClips.Length)]
                : ricochetClip;
            Play3D(clip, worldPos, 0.78f * sfxVolume, Random.Range(0.92f, 1.14f), 3.5f, 38f);
        }

        public void PlayFootstep(Vector3 worldPos, bool isSprinting, bool isLocalPlayer, bool isCrouching = false)
        {
            AudioClip[] bank = isSprinting && footstepRunClips != null && footstepRunClips.Length > 0
                ? footstepRunClips
                : footstepWalkClips;
            if (bank == null || bank.Length == 0) return;

            AudioClip clip = bank[Random.Range(0, bank.Length)];
            if (clip == null) return;

            float pitch = Random.Range(0.93f, 1.08f);
            float baseVol = isCrouching ? 0.16f : (isSprinting ? 0.48f : 0.32f);
            float vol = baseVol * sfxVolume;

            if (isLocalPlayer)
            {
                uiSource.pitch = pitch;
                uiSource.PlayOneShot(clip, vol);
                uiSource.pitch = 1f;
            }
            else
            {
                // Crisp 3D spatialized enemy footsteps for 1v1 Gunfight sound-play!
                Play3D(clip, worldPos, Mathf.Clamp01(baseVol * 1.45f) * sfxVolume, pitch, 2.5f, 28f);
            }
        }

        public void PlayLanding(Vector3 worldPos, bool isLocalPlayer)
        {
            if (footstepLandClips == null || footstepLandClips.Length == 0) return;
            AudioClip clip = footstepLandClips[Random.Range(0, footstepLandClips.Length)];
            if (clip == null) return;

            float pitch = Random.Range(0.94f, 1.06f);
            if (isLocalPlayer)
            {
                uiSource.pitch = pitch;
                uiSource.PlayOneShot(clip, 0.52f * sfxVolume);
                uiSource.pitch = 1f;
            }
            else
            {
                Play3D(clip, worldPos, 0.65f * sfxVolume, pitch, 3f, 28f);
            }
        }

        public void PlayWeaponEquip()
        {
            if (realWeaponEquipClip != null)
                uiSource.PlayOneShot(realWeaponEquipClip, 0.45f * sfxVolume);
        }

        public void PlayExplosion(Vector3 worldPos)
        {
            Play3D(explosionClip, worldPos, 0.85f * sfxVolume, Random.Range(0.92f, 1.08f), 5f, 45f);
        }

        public void PlayHitmarker(bool isHeadshot, bool isKill)
        {
            AudioSource src = hitmarkerSource != null ? hitmarkerSource : uiSource;
            if (isKill)
            {
                src.pitch = 1f;
                src.PlayOneShot(killClip, 0.95f * sfxVolume);
                if (isHeadshot)
                    src.PlayOneShot(headshotClip, 0.85f * sfxVolume);
            }
            else if (isHeadshot)
            {
                src.pitch = Random.Range(0.98f, 1.03f);
                src.PlayOneShot(headshotClip, 0.92f * sfxVolume);
                src.pitch = 1f;
            }
            else
            {
                // Slight micro-pitch variation (±3%) keeps full-auto SMG/AR hit chains crisp like MW2/MW2019
                src.pitch = Random.Range(0.97f, 1.03f);
                src.PlayOneShot(hitmarkerClip, 0.88f * sfxVolume);
                src.pitch = 1f;
            }
        }

        public void PlayReload(WeaponCategory category = WeaponCategory.AR)
        {
            AudioClip clip = reloadClip;
            if (category == WeaponCategory.SG && realReloadShotgun != null) clip = realReloadShotgun;
            else if (category == WeaponCategory.SR && realReloadSniper != null) clip = realReloadSniper;
            else if (realReloadRifle != null) clip = realReloadRifle;
            uiSource.PlayOneShot(clip, 0.65f * sfxVolume);
        }
        public void PlaySlide() => uiSource.PlayOneShot(slideClip, 0.5f * sfxVolume);
        public void PlayUiClick() => uiSource.PlayOneShot(uiClickClip, 0.55f * sfxVolume);
        public void PlayCountdownTick(bool finalGo)
        {
            uiSource.pitch = finalGo ? 1.5f : 1.0f;
            uiSource.PlayOneShot(countdownTickClip, 0.6f * sfxVolume);
            uiSource.pitch = 1f;
        }
        public void PlayRoundResult(bool playerWon)
        {
            uiSource.PlayOneShot(playerWon ? roundWinClip : roundLoseClip, 0.7f * sfxVolume);
        }

        private void Play3D(AudioClip clip, Vector3 pos, float volume, float pitch, float minDist, float maxDist)
        {
            if (clip == null) return;
            GameObject temp = new GameObject("SFX_3D");
            temp.transform.position = pos;
            AudioSource src = temp.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = volume;
            src.pitch = pitch;
            src.spatialBlend = 1f;
            src.minDistance = minDist;
            src.maxDistance = maxDist;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.Play();
            Destroy(temp, clip.length / Mathf.Max(0.1f, pitch) + 0.05f);
        }

        private void BuildAllClips()
        {
            gunshotClips[WeaponCategory.AR] = PrepareRealShot(realShotAR, 1.05f) ?? SynthesizeGunshot("Shot_AR", 0.16f, 180f, 55f, 0.85f, 12f);
            gunshotClips[WeaponCategory.SMG] = PrepareRealShot(realShotSMG, 0.85f) ?? SynthesizeGunshot("Shot_SMG", 0.10f, 320f, 110f, 0.75f, 22f);
            gunshotClips[WeaponCategory.SG] = PrepareRealShot(realShotSG, 1.25f) ?? SynthesizeGunshot("Shot_SG", 0.30f, 120f, 35f, 1.0f, 7f);
            gunshotClips[WeaponCategory.LMG] = PrepareRealShot(realShotLMG, 1.05f) ?? SynthesizeGunshot("Shot_LMG", 0.20f, 145f, 45f, 0.92f, 10f);
            gunshotClips[WeaponCategory.DMR] = PrepareRealShot(realShotDMR, 1.15f) ?? SynthesizeGunshot("Shot_DMR", 0.22f, 240f, 70f, 0.9f, 11f);
            gunshotClips[WeaponCategory.SR] = PrepareRealShot(realShotSR, 1.45f) ?? SynthesizeGunshot("Shot_SR", 0.42f, 150f, 32f, 1.0f, 5.5f);

            hitmarkerClip = customHitmarkerClip != null ? customHitmarkerClip : SynthesizeCodBodyHitmarker("CoD_Hitmarker_Body");
            headshotClip = customHeadshotClip != null ? customHeadshotClip : SynthesizeCodHeadshotHitmarker("CoD_Hitmarker_Headshot");
            killClip = customKillClip != null ? customKillClip : SynthesizeCodKillHitmarker("CoD_Hitmarker_Kill");
            ricochetClip = SynthesizeRicochet("Ricochet", 0.24f);
            explosionClip = realExplosion != null ? realExplosion : SynthesizeGunshot("Explosion", 0.45f, 90f, 22f, 1.0f, 4.5f);
            reloadClip = realReloadRifle != null ? realReloadRifle : SynthesizeReload("Reload", 0.22f);
            slideClip = realSlideClip != null ? realSlideClip : SynthesizeSlide("Slide", 0.35f);
            uiClickClip = realUiClickClip != null ? realUiClickClip : SynthesizeUiClick("UIClick", 0.03f);
            countdownTickClip = realCountdownClip != null ? realCountdownClip : SynthesizeTone("CountdownTick", 0.09f, 520f, 520f);
            roundWinClip = realRoundWinClip != null ? realRoundWinClip : SynthesizeTriad("RoundWin", new[] { 523.25f, 659.25f, 783.99f }, 0.13f);
            roundLoseClip = realRoundLoseClip != null ? realRoundLoseClip : SynthesizeTriad("RoundLose", new[] { 392.0f, 329.63f, 261.63f }, 0.15f);
            ambientClip = realAmbientLoop != null ? realAmbientLoop : SynthesizeAmbientBed("RoomTone", 4.0f);
        }

        /// <summary>
        /// Trims leading dead air from raw studio firearm recordings and normalizes peak loudness
        /// so every real gunshot has 0ms trigger latency and crisp punch.
        /// </summary>
        private static AudioClip PrepareRealShot(AudioClip src, float maxDurationSec)
        {
            if (src == null || src.samples <= 0) return null;
            int channels = src.channels;
            int totalFrames = src.samples;
            float[] raw = new float[totalFrames * channels];
            if (!src.GetData(raw, 0)) return src;

            // Find peak to compute adaptive trigger threshold
            float peak = 0f;
            for (int i = 0; i < raw.Length; i++)
            {
                float a = Mathf.Abs(raw[i]);
                if (a > peak) peak = a;
            }
            if (peak < 0.001f) return src;

            float threshold = peak * 0.08f;
            int startFrame = 0;
            for (int f = 0; f < totalFrames; f++)
            {
                float frameMax = 0f;
                int baseIdx = f * channels;
                for (int c = 0; c < channels; c++)
                {
                    float a = Mathf.Abs(raw[baseIdx + c]);
                    if (a > frameMax) frameMax = a;
                }
                if (frameMax >= threshold)
                {
                    startFrame = Mathf.Max(0, f - Mathf.RoundToInt(src.frequency * 0.004f));
                    break;
                }
            }

            int maxFrames = Mathf.RoundToInt(src.frequency * maxDurationSec);
            int outFrames = Mathf.Min(totalFrames - startFrame, maxFrames);
            if (outFrames < src.frequency / 20) return src;

            float[] trimmed = new float[outFrames * channels];
            float normGain = Mathf.Min(1.6f, 0.95f / peak);
            int fadeOutFrames = Mathf.Min(outFrames / 4, Mathf.RoundToInt(src.frequency * 0.08f));

            for (int f = 0; f < outFrames; f++)
            {
                float env = 1f;
                int distFromEnd = outFrames - 1 - f;
                if (distFromEnd < fadeOutFrames)
                    env = distFromEnd / (float)Mathf.Max(1, fadeOutFrames);

                int srcIdx = (startFrame + f) * channels;
                int dstIdx = f * channels;
                for (int c = 0; c < channels; c++)
                    trimmed[dstIdx + c] = Mathf.Clamp(raw[srcIdx + c] * normGain * env, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create(src.name + "_Trimmed", outFrames, channels, src.frequency, false);
            clip.SetData(trimmed, 0);
            return clip;
        }

        private static AudioClip SynthesizeGunshot(string name, float duration, float startFreq, float endFreq, float noiseMix, float decay)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            System.Random rng = new System.Random(name.GetHashCode());
            float phase = 0f;
            float lp = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float u = i / (float)samples;
                float env = Mathf.Exp(-decay * t);
                float freq = Mathf.Lerp(startFreq, endFreq, Mathf.Sqrt(u));
                phase += 2f * Mathf.PI * freq / SampleRate;

                float body = Mathf.Sin(phase) * (1f - noiseMix * 0.45f);
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = Mathf.Lerp(lp, white, 0.45f);
                float crack = Mathf.Exp(-65f * t) * white * 0.9f;

                float sample = (body + lp * noiseMix + crack) * env * 0.7f;
                data[i] = Mathf.Clamp(sample, -1f, 1f);
            }

            ApplyEdgeFade(data, 0.003f, 0.01f);
            return MakeClip(name, data);
        }

        /// <summary>
        /// Iconic Call of Duty (MW2 / MW2019) dry percussive "TCHK / THK" body hitmarker:
        /// sharp 3.4kHz snap transient + fast 760->160Hz punchy thud + tight dry slap tail.
        /// </summary>
        private static AudioClip SynthesizeCodBodyHitmarker(string name)
        {
            const float duration = 0.058f;
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            System.Random rng = new System.Random(1337);

            float popPhase = 0f;
            float bpLow = 0f, bpHigh = 0f;
            float slapLp = 0f, slapHp = 0f;
            float prevWhite = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;

                // 1. Dry tactile "thk" core (rapid downward pitch snap, zero musical ringing)
                float popFreq = 165f + 620f * Mathf.Exp(-240f * t);
                popPhase += 2f * Mathf.PI * popFreq / SampleRate;
                float popEnv = Mathf.Exp(-125f * t);
                float pop = Mathf.Sin(popPhase) * popEnv * 0.72f;

                // 2. Crisp high-mid "tck" click transient (classic CoD leather/stick snap around 2.8-4.5kHz)
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                float hp = white - prevWhite * 0.78f;
                prevWhite = white;
                bpLow = Mathf.Lerp(bpLow, hp, 0.42f);
                bpHigh = Mathf.Lerp(bpHigh, bpLow, 0.35f);
                float crispSnap = (bpLow - bpHigh * 0.45f) * Mathf.Exp(-195f * t) * 1.45f;

                // 3. Dry slap texture (900-1800Hz short grit right behind the transient)
                slapLp = Mathf.Lerp(slapLp, white, 0.24f);
                slapHp = Mathf.Lerp(slapHp, slapLp, 0.08f);
                float slap = (slapLp - slapHp) * (t > 0.002f ? Mathf.Exp(-105f * (t - 0.002f)) : (t / 0.002f)) * 0.85f;

                // Soft-clip saturation for punchy CoD loudness
                float raw = (pop + crispSnap + slap) * 1.65f;
                data[i] = (float)System.Math.Tanh(raw);
            }

            NormalizeAndFade(data, 0.0006f, 0.008f, 0.96f);
            return MakeClip(name, data);
        }

        /// <summary>
        /// Call of Duty headshot "TCHK + DINK-CRUNCH" helmet crack:
        /// blends the dry CoD body transient with a crisp metallic helmet ping & short bone/ceramic crunch.
        /// </summary>
        private static AudioClip SynthesizeCodHeadshotHitmarker(string name)
        {
            const float duration = 0.145f;
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            System.Random rng = new System.Random(4207);

            float popPhase = 0f, m1 = 0f, m2 = 0f, m3 = 0f;
            float lp = 0f, prevW = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;

                // CoD dry transient attack
                float popFreq = 190f + 680f * Mathf.Exp(-260f * t);
                popPhase += 2f * Mathf.PI * popFreq / SampleRate;
                float bodyPop = Mathf.Sin(popPhase) * Mathf.Exp(-120f * t) * 0.55f;

                // Crisp metallic helmet "DINK" overtones (slight downward pitch bend for realism)
                float bend = 1f + 0.035f * Mathf.Exp(-140f * t);
                m1 += 2f * Mathf.PI * (2420f * bend) / SampleRate;
                m2 += 2f * Mathf.PI * (3790f * bend) / SampleRate;
                m3 += 2f * Mathf.PI * (5410f * bend) / SampleRate;
                float pingEnv = Mathf.Exp(-26f * t);
                float ping = (Mathf.Sin(m1) * 0.52f + Mathf.Sin(m2) * 0.34f + Mathf.Sin(m3) * 0.18f) * pingEnv;

                // Short ceramic/armor crunch right after impact (3ms - 45ms)
                float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                float hp = w - prevW * 0.72f;
                prevW = w;
                lp = Mathf.Lerp(lp, hp, 0.48f);
                float crunchEnv = t < 0.003f ? (t / 0.003f) : Mathf.Exp(-68f * (t - 0.003f));
                float crunch = lp * crunchEnv * 0.95f;

                float raw = (bodyPop + ping * 0.92f + crunch) * 1.55f;
                data[i] = (float)System.Math.Tanh(raw);
            }

            NormalizeAndFade(data, 0.0006f, 0.014f, 0.98f);
            return MakeClip(name, data);
        }

        /// <summary>
        /// Call of Duty (MW2019 / Warzone) weighty "THK-CHHH" kill confirmation:
        /// deep chest sub-thump + heavy hitmarker snap + tight high-frequency confirmation tail.
        /// </summary>
        private static AudioClip SynthesizeCodKillHitmarker(string name)
        {
            const float duration = 0.195f;
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            System.Random rng = new System.Random(9001);

            float subPhase = 0f, midPhase = 0f, hiPhase = 0f;
            float bp1 = 0f, bp2 = 0f, prevW = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;

                // 1. Heavy low-end kill thump (210Hz -> 58Hz)
                float subFreq = 58f + 160f * Mathf.Exp(-75f * t);
                subPhase += 2f * Mathf.PI * subFreq / SampleRate;
                float sub = Mathf.Sin(subPhase) * Mathf.Exp(-28f * t) * 0.85f;

                // 2. Heavy CoD hitmarker crack at 0ms
                float midFreq = 180f + 720f * Mathf.Exp(-230f * t);
                midPhase += 2f * Mathf.PI * midFreq / SampleRate;
                float hitCrack = Mathf.Sin(midPhase) * Mathf.Exp(-110f * t) * 0.65f;

                // 3. Signature MW2019 delayed "CHHH / SHING" air-slice confirm (starts ~16ms)
                float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                float hp = w - prevW * 0.82f;
                prevW = w;
                bp1 = Mathf.Lerp(bp1, hp, 0.52f);
                bp2 = Mathf.Lerp(bp2, bp1, 0.25f);
                float shingNoise = (bp1 - bp2 * 0.4f);

                float tailEnv = 0f;
                if (t >= 0.012f)
                {
                    float td = t - 0.012f;
                    tailEnv = Mathf.Min(1f, td / 0.008f) * Mathf.Exp(-24f * td);
                }
                hiPhase += 2f * Mathf.PI * 1980f / SampleRate;
                float tailTone = Mathf.Sin(hiPhase) * tailEnv * 0.22f;
                float tail = (shingNoise * 0.92f * tailEnv) + tailTone;

                float initialNoise = shingNoise * Mathf.Exp(-180f * t) * 1.15f;
                float raw = (sub + hitCrack + initialNoise + tail) * 1.55f;
                data[i] = (float)System.Math.Tanh(raw);
            }

            NormalizeAndFade(data, 0.0006f, 0.018f, 0.98f);
            return MakeClip(name, data);
        }

        private static void NormalizeAndFade(float[] data, float fadeInSec, float fadeOutSec, float targetPeak)
        {
            float peak = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float a = Mathf.Abs(data[i]);
                if (a > peak) peak = a;
            }
            if (peak > 0.0001f)
            {
                float gain = targetPeak / peak;
                for (int i = 0; i < data.Length; i++)
                    data[i] *= gain;
            }
            ApplyEdgeFade(data, fadeInSec, fadeOutSec);
        }

        private static AudioClip SynthesizeRicochet(string name, float duration)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            float phase = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float u = i / (float)samples;
                // Classic metallic zing: sweep up briefly then slide down
                float freq = u < 0.18f ? Mathf.Lerp(1600f, 3400f, u / 0.18f) : Mathf.Lerp(3400f, 950f, (u - 0.18f) / 0.82f);
                phase += 2f * Mathf.PI * freq / SampleRate;
                float env = Mathf.Exp(-12f * t);
                data[i] = Mathf.Clamp((Mathf.Sin(phase) * 0.65f + Mathf.Sin(phase * 1.5f) * 0.25f) * env, -1f, 1f);
            }
            ApplyEdgeFade(data, 0.003f, 0.015f);
            return MakeClip(name, data);
        }

        private static AudioClip SynthesizeReload(string name, float duration)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            System.Random rng = new System.Random(101);
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                // Double mechanical click
                float click1 = Mathf.Exp(-90f * t);
                float click2 = t > 0.11f ? Mathf.Exp(-90f * (t - 0.11f)) : 0f;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                float tone = Mathf.Sin(2f * Mathf.PI * 620f * t);
                data[i] = Mathf.Clamp((white * 0.45f + tone * 0.45f) * (click1 + click2) * 0.7f, -1f, 1f);
            }
            ApplyEdgeFade(data, 0.003f, 0.01f);
            return MakeClip(name, data);
        }

        private static AudioClip SynthesizeSlide(string name, float duration)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            System.Random rng = new System.Random(202);
            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                float u = i / (float)samples;
                float env = Mathf.Sin(u * Mathf.PI) * (1f - u * 0.4f);
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = Mathf.Lerp(lp, white, 0.16f);
                data[i] = Mathf.Clamp(lp * env * 0.85f, -1f, 1f);
            }
            ApplyEdgeFade(data, 0.01f, 0.02f);
            return MakeClip(name, data);
        }

        private static AudioClip SynthesizeUiClick(string name, float duration)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            float phase = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                phase += 2f * Mathf.PI * 1150f / SampleRate;
                data[i] = Mathf.Sin(phase) * Mathf.Exp(-120f * t) * 0.55f;
            }
            ApplyEdgeFade(data, 0.002f, 0.004f);
            return MakeClip(name, data);
        }

        private static AudioClip SynthesizeTone(string name, float duration, float fStart, float fEnd)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            float phase = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float u = i / (float)samples;
                phase += 2f * Mathf.PI * Mathf.Lerp(fStart, fEnd, u) / SampleRate;
                data[i] = Mathf.Sin(phase) * Mathf.Exp(-18f * t) * 0.55f;
            }
            ApplyEdgeFade(data, 0.005f, 0.01f);
            return MakeClip(name, data);
        }

        private static AudioClip SynthesizeTriad(string name, float[] notes, float noteDur)
        {
            int totalSamples = Mathf.CeilToInt(SampleRate * (noteDur * notes.Length + 0.08f));
            float[] data = new float[totalSamples];

            for (int n = 0; n < notes.Length; n++)
            {
                int startSample = Mathf.FloorToInt(n * noteDur * 0.85f * SampleRate);
                int len = Mathf.CeilToInt((noteDur + 0.06f) * SampleRate);
                float freq = notes[n];
                for (int i = 0; i < len && startSample + i < totalSamples; i++)
                {
                    float t = i / (float)SampleRate;
                    float env = Mathf.Min(1f, t / 0.008f) * Mathf.Exp(-9f * t);
                    float wave = Mathf.Sin(2f * Mathf.PI * freq * t) * 0.7f + Mathf.Sin(4f * Mathf.PI * freq * t) * 0.15f;
                    data[startSample + i] = Mathf.Clamp(data[startSample + i] + wave * env * 0.45f, -1f, 1f);
                }
            }
            ApplyEdgeFade(data, 0.005f, 0.015f);
            return MakeClip(name, data);
        }

        private static AudioClip SynthesizeAmbientBed(string name, float duration)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            System.Random rng = new System.Random(777);
            float brown = 0f;
            for (int i = 0; i < samples; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                brown = Mathf.Clamp(brown * 0.992f + white * 0.04f, -1f, 1f);
                float t = i / (float)SampleRate;
                float hum = Mathf.Sin(2f * Mathf.PI * 58f * t) * 0.08f;
                data[i] = Mathf.Clamp((brown * 0.35f + hum) * 0.4f, -1f, 1f);
            }
            // Seamless crossfade loop ends
            int fadeLen = Mathf.Min(samples / 10, SampleRate / 4);
            for (int i = 0; i < fadeLen; i++)
            {
                float alpha = i / (float)fadeLen;
                data[i] = Mathf.Lerp(data[samples - fadeLen + i], data[i], alpha);
            }
            return MakeClip(name, data);
        }

        private static void ApplyEdgeFade(float[] data, float fadeInSec, float fadeOutSec)
        {
            int inSamples = Mathf.Min(data.Length / 2, Mathf.CeilToInt(SampleRate * fadeInSec));
            int outSamples = Mathf.Min(data.Length / 2, Mathf.CeilToInt(SampleRate * fadeOutSec));
            for (int i = 0; i < inSamples; i++)
                data[i] *= i / (float)Mathf.Max(1, inSamples);
            for (int i = 0; i < outSamples; i++)
                data[data.Length - 1 - i] *= i / (float)Mathf.Max(1, outSamples);
        }

        private static AudioClip MakeClip(string name, float[] data)
        {
            AudioClip clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
