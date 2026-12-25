#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;
using AugmentedFPS.AI;
using AugmentedFPS.Combat;
using AugmentedFPS.Core;
using AugmentedFPS.Match;
using AugmentedFPS.Networking;
using AugmentedFPS.Player;
using AugmentedFPS.UI;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Managing.Timing;
using FishNet.Managing.Transporting;
using FishNet.Object;
using FishNet.Transporting;
using FishNet.Transporting.Multipass;
using FishNet.Transporting.Tugboat;

namespace AugmentedFPS.Editor
{
    /// <summary>
    /// Reproducible builder for the photorealistic CC0 AugmentedFPS 1v1 Killhouse prototype:
    /// wires 2K Poly Haven PBR textures & HDRI skybox, 6 real 3D military/industrial FBX props,
    /// Post-Processing Stack v2 (ACES + Bloom + AO + Vignette), real live-fire CC0 firearm WAVs,
    /// 6 WeaponData SOs (AR, SMG, SG, LMG, DMR, SR), and 8 AugmentData SOs.
    /// </summary>
    public static class ProjectSetupBuilder
    {
        private const string WeaponsDir = "Assets/Data/Weapons";
        private const string AugmentsDir = "Assets/Data/Augments";
        private const string MaterialsDir = "Assets/Materials";
        private const string ArtPbrDir = "Assets/Art/PBR";
        private const string ArtModelsDir = "Assets/Art/Models";
        private const string ArtHdriPath = "Assets/Art/HDRI/abandoned_hopper_terminal_04_2k.hdr";
        private const string RealSfxDir = "Assets/Audio/RealSFX";
        private const string PostProfilePath = "Assets/Data/Killhouse_PostProcessProfile.asset";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string M4PbrMatPath = "Assets/Materials/Mat_M4A1_RealPBR.mat";

        [InitializeOnLoadMethod]
        private static void AutoBindM4TexturesOnce()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;

                // 1. Auto-bind 4K M4 PBR textures if needed
                if (File.Exists("Assets/Art/Weapons/AR/Textures/M4_Base_color.png"))
                {
                    WeaponData ar = AssetDatabase.LoadAssetAtPath<WeaponData>($"{WeaponsDir}/AR_M4A1.asset");
                    if (ar != null && ar.customGunMaterial == null)
                    {
                        Material m4Mat = BuildOrUpdateM4PbrMaterial();
                        if (m4Mat != null)
                        {
                            ar.customGunMaterial = m4Mat;
                            EditorUtility.SetDirty(ar);
                            AssetDatabase.SaveAssets();
                        }
                    }
                }

                // 2. Auto-upgrade SampleScene once with 200 HP, 3-Lane 2F map, and prefab-spawned NetworkDuelManager
                string sceneText = File.Exists(ScenePath) ? File.ReadAllText(ScenePath) : string.Empty;
                bool needsSceneUpgrade = string.IsNullOrEmpty(sceneText)
                    || !sceneText.Contains("Arena_Overpass3Lane")
                    || !File.Exists("Assets/Prefabs/NetworkDuelManagerPrefab.prefab");
                if (needsSceneUpgrade)
                {
                    if (File.Exists($"{AugmentsDir}/Aug_Explosive.asset"))
                        AssetDatabase.DeleteAsset($"{AugmentsDir}/Aug_Explosive.asset");
                    BuildCompleteScene();
                    Debug.Log("[AugmentedFPS] Auto-upgraded SampleScene with FishNet v4 + FishySteamworks (Steam AppID 480) 1v1 Multiplayer!");
                }
            };
        }

        private static Material BuildOrUpdateM4PbrMaterial()
        {
            const string texDir = "Assets/Art/Weapons/AR/Textures";
            if (!Directory.Exists(texDir)) return null;

            string basePath = $"{texDir}/M4_Base_color.png";
            string normPath = $"{texDir}/M4_Normal_OpenGL.png";
            string metSmoothPath = $"{texDir}/M4_MetallicSmoothness.png";
            string aoPath = $"{texDir}/M4_Mixed_AO.png";

            // Configure proper Unity importer flags (NormalMap + Linear MetallicSmoothness)
            TextureImporter normImp = AssetImporter.GetAtPath(normPath) as TextureImporter;
            if (normImp != null && normImp.textureType != TextureImporterType.NormalMap)
            {
                normImp.textureType = TextureImporterType.NormalMap;
                normImp.SaveAndReimport();
            }
            TextureImporter metImp = AssetImporter.GetAtPath(metSmoothPath) as TextureImporter;
            if (metImp != null && metImp.sRGBTexture)
            {
                metImp.sRGBTexture = false;
                metImp.SaveAndReimport();
            }

            Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(basePath);
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(normPath);
            Texture2D metSmooth = AssetDatabase.LoadAssetAtPath<Texture2D>(metSmoothPath);
            Texture2D ao = AssetDatabase.LoadAssetAtPath<Texture2D>(aoPath);
            if (albedo == null) return null;

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(M4PbrMatPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, M4PbrMatPath);
            }

            mat.color = Color.white;
            mat.SetTexture("_MainTex", albedo);
            if (metSmooth != null)
            {
                mat.EnableKeyword("_METALLICGLOSSMAP");
                mat.SetTexture("_MetallicGlossMap", metSmooth);
                mat.SetFloat("_Metallic", 1.0f);
                mat.SetFloat("_Glossiness", 0.92f);
                mat.SetFloat("_GlossMapScale", 0.92f);
            }
            if (normal != null)
            {
                mat.EnableKeyword("_NORMALMAP");
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", 1.0f);
            }
            if (ao != null)
            {
                mat.SetTexture("_OcclusionMap", ao);
                mat.SetFloat("_OcclusionStrength", 0.85f);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        [MenuItem("AugmentedFPS/Build Complete 1v1 Prototype Scene")]
        public static void BuildCompleteScene()
        {
            EnsureDir("Assets/Data");
            EnsureDir(WeaponsDir);
            EnsureDir(AugmentsDir);
            EnsureDir(MaterialsDir);

            // 0. Configure Texture Importers (Normal Maps + HDRI Panoramic)
            ConfigureImportedArtTextures();

            // 1. Create ScriptableObject Catalogs
            List<WeaponData> weapons = CreateWeaponAssets();
            List<AugmentData> augments = CreateAugmentAssets();

            // 2. Create Photorealistic 2K PBR Materials
            Material floorMat = BuildPbrMaterial("Mat_Floor", "concrete_floor_worn_001", new Color(0.62f, 0.64f, 0.66f), 0.06f, 0.25f, new Vector2(7f, 8f), 1.2f);
            Material floorLaneMat = BuildPbrMaterial("Mat_FloorLane", "concrete_floor_worn_001", new Color(0.45f, 0.48f, 0.52f), 0.10f, 0.32f, new Vector2(2f, 8f), 0.95f);
            Material wallMat = BuildPbrMaterial("Mat_Wall", "concrete_wall_006", new Color(0.58f, 0.60f, 0.63f), 0.06f, 0.22f, new Vector2(6f, 1.8f), 1.3f);
            Material coverMat = BuildPbrMaterial("Mat_CoverPrimary", "corrugated_iron_02", new Color(0.56f, 0.59f, 0.63f), 0.50f, 0.40f, new Vector2(1.5f, 1f), 1.15f);
            Material trimMat = BuildPbrMaterial("Mat_CoverTrim", "box_profile_metal_sheet", new Color(0.46f, 0.50f, 0.54f), 0.58f, 0.48f, new Vector2(3f, 0.5f), 0.9f);
            Material ricochetMat = BuildPbrMaterial("Mat_RicochetPlate", "blue_metal_plate", new Color(0.62f, 0.66f, 0.72f), 0.72f, 0.62f, new Vector2(1.5f, 1.3f), 1.0f, GamePalette.Accent * 0.06f);

            // Realistic PBR Weapon Materials (brushed steel, parkerized gunmetal, matte polymer)
            Material gunDarkMat = BuildPbrMaterial("Mat_GunDark_PBR", "blue_metal_plate", new Color(0.24f, 0.27f, 0.31f), 0.72f, 0.58f, new Vector2(2f, 2f), 0.45f);
            Material gunMidMat = BuildPbrMaterial("Mat_GunMid_PBR", "blue_metal_plate", new Color(0.46f, 0.50f, 0.56f), 0.80f, 0.66f, new Vector2(2f, 2f), 0.35f);
            Material gunPolymerMat = BuildPbrMaterial("Mat_GunPolymer_PBR", "concrete_floor_worn_001", new Color(0.20f, 0.22f, 0.25f), 0.12f, 0.30f, new Vector2(4f, 4f), 0.22f);
            Material gunRailMat = BuildPbrMaterial("Mat_GunRail_PBR", "box_profile_metal_sheet", new Color(0.52f, 0.56f, 0.62f), 0.82f, 0.68f, new Vector2(3f, 3f), 0.35f);

            Material accentEmissiveMat = SaveMaterial("Mat_AccentEmissive", GamePalette.Accent, 0.2f, 0.7f, GamePalette.Accent * 1.8f);
            Material playerZoneMat = SaveMaterial("Mat_PlayerZone", GamePalette.PlayerTeam, 0.2f, 0.6f, GamePalette.PlayerTeam * 0.85f);
            Material enemyZoneMat = SaveMaterial("Mat_EnemyZone", GamePalette.EnemyTeam, 0.2f, 0.6f, GamePalette.EnemyTeam * 0.85f);
            Material botBodyMat = BuildPbrMaterial("Mat_BotBody", "corrugated_iron_02", new Color(0.82f, 0.24f, 0.22f), 0.25f, 0.38f, new Vector2(2f, 2f), 0.4f);
            Material botArmorMat = BuildPbrMaterial("Mat_BotArmor", "blue_metal_plate", new Color(0.24f, 0.27f, 0.31f), 0.62f, 0.48f, new Vector2(2f, 2f), 0.45f);
            Material botVisorMat = SaveMaterial("Mat_BotVisor", GamePalette.AccentBright, 0.1f, 0.9f, GamePalette.AccentBright * 1.9f);
            Material skyboxMat = BuildRealisticSkybox("Mat_KillhouseSky");

            // 3. Create fresh scene
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 4. Lighting & 2K HDRI Environment Reflections (crisp Linear PBR + MSAA)
            SetupLighting(skyboxMat);

            // 5A. Map 0: Symmetric 1v1 CQB Killhouse Arena + Real Photorealistic 3D Props
            Transform arenaKillhouse = new GameObject("Arena_Killhouse").transform;
            BuildArenaGeometry(arenaKillhouse, floorMat, floorLaneMat, wallMat, coverMat, trimMat, ricochetMat, accentEmissiveMat, playerZoneMat, enemyZoneMat);
            PlaceRealistic3DProps(arenaKillhouse);
            CreatePointLight(arenaKillhouse, "Light_PlayerSpawn", new Vector3(0f, 3.8f, -11.5f), GamePalette.PlayerTeam, 11f, 1.1f);
            CreatePointLight(arenaKillhouse, "Light_BotSpawn", new Vector3(0f, 3.8f, 11.5f), GamePalette.EnemyTeam, 11f, 1.1f);
            CreatePointLight(arenaKillhouse, "Light_CenterOverhead", new Vector3(0f, 5.2f, 0f), new Color(1f, 0.91f, 0.78f), 15f, 1.0f);

            GameObject spawnAObj = new GameObject("Spawn_A_Player");
            spawnAObj.transform.SetParent(arenaKillhouse, false);
            spawnAObj.transform.position = new Vector3(0f, 0.1f, -11.5f);
            spawnAObj.transform.rotation = Quaternion.Euler(0f, 0f, 0f);

            GameObject spawnBObj = new GameObject("Spawn_B_Bot");
            spawnBObj.transform.SetParent(arenaKillhouse, false);
            spawnBObj.transform.position = new Vector3(0f, 0.1f, 11.5f);
            spawnBObj.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

            Transform[] waypointsKillhouse = CreateWaypoints(arenaKillhouse);

            // 5B. Map 1: Longer 3-Lane CoD Arena WITH Playable 2nd Floor Command Overpass (36m x 56m)
            Transform arena3Lane = new GameObject("Arena_Overpass3Lane").transform;
            BuildOverpass3LaneArena(arena3Lane, floorMat, floorLaneMat, wallMat, coverMat, trimMat, ricochetMat, accentEmissiveMat, playerZoneMat, enemyZoneMat);
            PlaceOverpass3LaneProps(arena3Lane);

            GameObject spawnA3Lane = new GameObject("Spawn_A_3Lane");
            spawnA3Lane.transform.SetParent(arena3Lane, false);
            spawnA3Lane.transform.position = new Vector3(0f, 0.1f, -24.5f);
            spawnA3Lane.transform.rotation = Quaternion.Euler(0f, 0f, 0f);

            GameObject spawnB3Lane = new GameObject("Spawn_B_3Lane");
            spawnB3Lane.transform.SetParent(arena3Lane, false);
            spawnB3Lane.transform.position = new Vector3(0f, 0.1f, 24.5f);
            spawnB3Lane.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

            Transform[] waypoints3Lane = CreateOverpass3LaneWaypoints(arena3Lane);

            // Default active map: Overpass 3-Lane (2nd Floor)
            arenaKillhouse.gameObject.SetActive(false);
            arena3Lane.gameObject.SetActive(true);

            // 6. Title Orbit Camera (HDR + Hardware MSAA + AudioListener so Title has zero audio warnings)
            GameObject titleCamObj = new GameObject("TitleOrbitCamera");
            Camera titleCam = titleCamObj.AddComponent<Camera>();
            titleCam.fieldOfView = 58f;
            titleCam.allowHDR = true;
            titleCam.allowMSAA = true;
            titleCam.clearFlags = CameraClearFlags.Skybox;
            titleCamObj.AddComponent<AudioListener>();
            titleCamObj.transform.position = new Vector3(18.5f, 8.8f, -18.5f);
            titleCamObj.transform.LookAt(new Vector3(0f, 2.8f, 0f));

            // 7. Player Rig (HDR + Hardware MSAA + PBR Weapon Materials + Shared EOTech)
            GameObject sharedHolo = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Optics/Holo/exps3_done.fbx");
            FPSMotor playerMotor = BuildPlayerRig(
                spawnA3Lane.transform.position,
                spawnA3Lane.transform.rotation,
                gunDarkMat, gunMidMat, gunPolymerMat, gunRailMat, sharedHolo,
                out HealthComponent playerHealth,
                out WeaponController playerWeapon,
                out AugmentLoadout playerAugments);

            // 7.5. Dedicated 3D Gunsmith Showcase Turntable Stage (Main Menu live weapon customization!)
            GunsmithPreview gunsmithPreview = BuildGunsmithStage(playerWeapon, wallMat);

            // 8. Bot Rig (Tactical silhouette with PBR armor + Head/Body hitboxes)
            DuelBotAI botAI = BuildBotRig(
                spawnB3Lane.transform.position,
                spawnB3Lane.transform.rotation,
                botBodyMat, botArmorMat, botVisorMat,
                playerMotor.transform,
                waypoints3Lane,
                out HealthComponent botHealth,
                out WeaponController botWeapon,
                out AugmentLoadout botAugments);

            // 9. Audio (Real Studio Live-Fire CC0 Clips), WarFX Combat VFX Library, RoundManager, HUD & EventSystem
            GameObject managersObj = new GameObject("GameManagers");
            GameAudio audio = managersObj.AddComponent<GameAudio>();
            WireRealAudioClips(audio);

            CombatVfxLibrary vfxLib = managersObj.AddComponent<CombatVfxLibrary>();
            WireWarFxPrefabs(vfxLib);

            RoundManager rm = managersObj.AddComponent<RoundManager>();
            rm.winsRequired = 5;
            rm.countdownDuration = 3f;
            rm.allWeapons = weapons;
            rm.allAugments = augments;
            rm.playerMotor = playerMotor;
            rm.playerHealth = playerHealth;
            rm.playerWeapon = playerWeapon;
            rm.playerAugments = playerAugments;
            rm.botAI = botAI;
            rm.botHealth = botHealth;
            rm.botWeapon = botWeapon;
            rm.botAugments = botAugments;
            rm.titleCamera = titleCam;
            rm.spawnPointA = spawnA3Lane.transform;
            rm.spawnPointB = spawnB3Lane.transform;
            rm.arenaMaps = new List<ArenaMapConfig>
            {
                new ArenaMapConfig
                {
                    mapName = "KILLHOUSE",
                    mapSubtitle = "근접 1v1 · 단거리 아레나",
                    arenaRoot = arenaKillhouse.gameObject,
                    spawnPointA = spawnAObj.transform,
                    spawnPointB = spawnBObj.transform,
                    tacticalWaypoints = waypointsKillhouse,
                    titleOrbitCenter = new Vector3(0f, 1.3f, 0f),
                    titleOrbitRadius = 10.2f,
                    titleOrbitHeight = 4.4f
                },
                new ArenaMapConfig
                {
                    mapName = "OVERPASS 3-LANE",
                    mapSubtitle = "장거리 3라인 · 중앙 2층 복층",
                    arenaRoot = arena3Lane.gameObject,
                    spawnPointA = spawnA3Lane.transform,
                    spawnPointB = spawnB3Lane.transform,
                    tacticalWaypoints = waypoints3Lane,
                    titleOrbitCenter = new Vector3(0f, 2.8f, 0f),
                    titleOrbitRadius = 18.5f,
                    titleOrbitHeight = 8.8f
                }
            };

            // 10. FishNet v4 + FishySteamworks (Steam AppID 480) + Tugboat (LAN) 1v1 Multiplayer Setup
            EnsureDir("Assets/Prefabs");
            NetworkObject netPlayerPrefab = BuildNetworkPlayerPrefab(
                gunDarkMat, gunMidMat, gunPolymerMat, gunRailMat, sharedHolo,
                botBodyMat, botArmorMat, botVisorMat);
            BuildFishNetMultiplayerObjects(netPlayerPrefab);

            GameObject hudObj = new GameObject("GameHUD_Canvas");
            GameHUD hud = hudObj.AddComponent<GameHUD>();
            hud.roundManager = rm;
            hud.playerMotor = playerMotor;
            hud.playerHealth = playerHealth;
            hud.playerWeapon = playerWeapon;
            hud.playerAugments = playerAugments;
            hud.gunsmithPreview = gunsmithPreview;

            GameObject esObj = new GameObject("EventSystem");
            esObj.AddComponent<EventSystem>();
            esObj.AddComponent<StandaloneInputModule>();

            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[AugmentedFPS] Photorealistic 1v1 Arena + FishNet v4 & FishySteamworks (Steam AppID 480) built successfully!");
        }

        private static NetworkObject BuildNetworkPlayerPrefab(
            Material gunDarkMat,
            Material gunMidMat,
            Material gunPolymerMat,
            Material gunRailMat,
            GameObject sharedEotechPrefab,
            Material bodyMat,
            Material armorMat,
            Material visorMat)
        {
            const string prefabPath = "Assets/Prefabs/NetworkPlayerPrefab.prefab";

            GameObject root = new GameObject("NetworkPlayerPrefab");
            NetworkObject nob = root.AddComponent<NetworkObject>();

            CharacterController cc = root.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.radius = 0.38f;
            cc.center = new Vector3(0f, 0.9f, 0f);
            cc.stepOffset = 0.35f;

            HealthComponent health = root.AddComponent<HealthComponent>();
            health.isPlayer = false;
            health.SetMaxHealth(200f);

            AugmentLoadout augLoadout = root.AddComponent<AugmentLoadout>();
            LagCompensationHistory lagHist = root.AddComponent<LagCompensationHistory>();

            WeaponController weaponCtrl = root.AddComponent<WeaponController>();
            weaponCtrl.ownerHealth = health;
            weaponCtrl.augmentLoadout = augLoadout;
            weaponCtrl.isLocalPlayer = false;
            weaponCtrl.gunDarkMat = gunDarkMat;
            weaponCtrl.gunMidMat = gunMidMat;
            weaponCtrl.gunPolymerMat = gunPolymerMat;
            weaponCtrl.gunRailMat = gunRailMat;
            weaponCtrl.sharedEotechPrefab = sharedEotechPrefab;

            // 1st-Person Camera Pivot & ViewModelMount (activated ONLY on local Owner)
            GameObject camPivot = new GameObject("CameraPivot");
            camPivot.transform.SetParent(root.transform, false);
            camPivot.transform.localPosition = new Vector3(0f, 1.56f, 0f);

            GameObject camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            camObj.transform.SetParent(camPivot.transform, false);
            Camera cam = camObj.AddComponent<Camera>();
            cam.fieldOfView = 82f;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            cam.nearClipPlane = 0.04f;
            cam.farClipPlane = 200f;
            AudioListener listener = camObj.AddComponent<AudioListener>();
            listener.enabled = false;

            GameObject vmMount = new GameObject("ViewModelMount");
            vmMount.transform.SetParent(camObj.transform, false);
            camObj.SetActive(false);

            // Dedicated Trigger Hitboxes for opponent raycasts (disabled on Owner)
            GameObject bodyHbObj = new GameObject("NetBodyHitbox");
            bodyHbObj.transform.SetParent(root.transform, false);
            CapsuleCollider bodyCol = bodyHbObj.AddComponent<CapsuleCollider>();
            bodyCol.isTrigger = true;
            bodyCol.radius = 0.44f;
            bodyCol.height = 1.36f;
            bodyCol.center = new Vector3(0f, 0.68f, 0f);
            Hitbox bodyHb = bodyHbObj.AddComponent<Hitbox>();
            bodyHb.owner = health;
            bodyHb.isHeadshot = false;

            GameObject headHbObj = new GameObject("NetHeadHitbox");
            headHbObj.transform.SetParent(root.transform, false);
            SphereCollider headCol = headHbObj.AddComponent<SphereCollider>();
            headCol.isTrigger = true;
            headCol.radius = 0.27f;
            headCol.center = new Vector3(0f, 1.59f, 0f);
            Hitbox headHb = headHbObj.AddComponent<Hitbox>();
            headHb.owner = health;
            headHb.isHeadshot = true;

            // 3rd-Person Soldier Visuals (shown ONLY to opponent!)
            GameObject visual = new GameObject("ThirdPersonVisuals");
            visual.transform.SetParent(root.transform, false);
            CreateBotVisualPart(visual.transform, "LegL", PrimitiveType.Capsule, new Vector3(-0.16f, 0.42f, 0f), new Vector3(0.18f, 0.42f, 0.18f), armorMat);
            CreateBotVisualPart(visual.transform, "LegR", PrimitiveType.Capsule, new Vector3(0.16f, 0.42f, 0f), new Vector3(0.18f, 0.42f, 0.18f), armorMat);
            CreateBotVisualPart(visual.transform, "Torso", PrimitiveType.Cube, new Vector3(0f, 1.06f, 0f), new Vector3(0.52f, 0.62f, 0.30f), bodyMat);
            CreateBotVisualPart(visual.transform, "ChestRig", PrimitiveType.Cube, new Vector3(0f, 1.08f, 0.04f), new Vector3(0.46f, 0.44f, 0.32f), armorMat);
            CreateBotVisualPart(visual.transform, "ShoulderL", PrimitiveType.Sphere, new Vector3(-0.34f, 1.28f, 0f), new Vector3(0.22f, 0.22f, 0.22f), bodyMat);
            CreateBotVisualPart(visual.transform, "ShoulderR", PrimitiveType.Sphere, new Vector3(0.34f, 1.28f, 0f), new Vector3(0.22f, 0.22f, 0.22f), bodyMat);
            CreateBotVisualPart(visual.transform, "Head", PrimitiveType.Sphere, new Vector3(0f, 1.58f, 0f), new Vector3(0.36f, 0.38f, 0.36f), bodyMat);
            CreateBotVisualPart(visual.transform, "Visor", PrimitiveType.Cube, new Vector3(0f, 1.60f, 0.16f), new Vector3(0.28f, 0.10f, 0.10f), visorMat);

            GameObject gun = GameObject.CreatePrimitive(PrimitiveType.Cube);
            gun.name = "RemoteWeaponProp";
            Object.DestroyImmediate(gun.GetComponent<Collider>());
            gun.transform.SetParent(visual.transform, false);
            gun.transform.localPosition = new Vector3(0.28f, 1.14f, 0.42f);
            gun.transform.localScale = new Vector3(0.08f, 0.11f, 0.72f);
            gun.GetComponent<Renderer>().sharedMaterial = armorMat;

            GameObject muzzle = new GameObject("RemoteMuzzle");
            muzzle.transform.SetParent(gun.transform, false);
            muzzle.transform.localPosition = new Vector3(0f, 0f, 0.55f);
            weaponCtrl.worldMuzzleFallback = muzzle.transform;

            NetworkPlayerController npc = root.AddComponent<NetworkPlayerController>();
            npc.playerCamera = cam;
            npc.playerAudioListener = listener;
            npc.cameraPivot = camPivot.transform;
            npc.viewModelMount = vmMount.transform;
            npc.thirdPersonVisuals = visual;
            npc.remoteMuzzlePoint = muzzle.transform;
            npc.cc = cc;
            npc.healthComponent = health;
            npc.augmentLoadout = augLoadout;
            npc.weaponController = weaponCtrl;
            npc.lagHistory = lagHist;

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return savedPrefab.GetComponent<NetworkObject>();
        }

        private static void BuildFishNetMultiplayerObjects(NetworkObject netPlayerPrefab)
        {
            // 1. Create NetworkDuelManager as a Network Prefab (avoids scene-ID reserialization errors!)
            const string duelPrefabPath = "Assets/Prefabs/NetworkDuelManagerPrefab.prefab";
            GameObject duelTemp = new GameObject("NetworkDuelManagerPrefab");
            duelTemp.AddComponent<NetworkObject>();
            NetworkDuelManager duelMgr = duelTemp.AddComponent<NetworkDuelManager>();
            duelMgr.playerPrefab = netPlayerPrefab;
            duelMgr.winsRequired = 5;
            duelMgr.countdownDuration = 3f;
            GameObject savedDuelPrefab = PrefabUtility.SaveAsPrefabAsset(duelTemp, duelPrefabPath);
            Object.DestroyImmediate(duelTemp);
            NetworkObject duelMgrPrefabNob = savedDuelPrefab.GetComponent<NetworkObject>();

            // 2. Spawnable Prefabs collection asset for FishNet NetworkManager
            const string prefabsAssetPath = "Assets/Data/NetworkSpawnablePrefabs.asset";
            SinglePrefabObjects spawnables = AssetDatabase.LoadAssetAtPath<SinglePrefabObjects>(prefabsAssetPath);
            if (spawnables == null)
            {
                spawnables = ScriptableObject.CreateInstance<SinglePrefabObjects>();
                AssetDatabase.CreateAsset(spawnables, prefabsAssetPath);
            }
            spawnables.Clear();
            if (netPlayerPrefab != null)
                spawnables.AddObject(netPlayerPrefab, checkForDuplicates: true, initializeAdded: false);
            if (duelMgrPrefabNob != null)
                spawnables.AddObject(duelMgrPrefabNob, checkForDuplicates: true, initializeAdded: false);
            EditorUtility.SetDirty(spawnables);

            // 3. NetworkManager object (NO NetworkObject allowed on NetworkManager per FishNet!)
            GameObject nmObj = new GameObject("NetworkManager");
            NetworkManager nm = nmObj.AddComponent<NetworkManager>();
            nm.SpawnablePrefabs = spawnables;

            TimeManager tm = nmObj.AddComponent<TimeManager>();
            SerializedObject tmSo = new SerializedObject(tm);
            SerializedProperty tickProp = tmSo.FindProperty("_tickRate");
            if (tickProp != null) tickProp.intValue = 60;
            tmSo.ApplyModifiedPropertiesWithoutUndo();

            TransportManager transportMgr = nmObj.AddComponent<TransportManager>();
            Multipass multipass = nmObj.AddComponent<Multipass>();
            multipass.GlobalServerActions = false;

            FishySteamworks.FishySteamworks steamTr = nmObj.AddComponent<FishySteamworks.FishySteamworks>();
            SerializedObject steamSo = new SerializedObject(steamTr);
            SerializedProperty p2pProp = steamSo.FindProperty("_peerToPeer");
            if (p2pProp != null) p2pProp.boolValue = true;
            SerializedProperty steamMaxProp = steamSo.FindProperty("_maximumClients");
            if (steamMaxProp != null) steamMaxProp.intValue = 2;
            steamSo.ApplyModifiedPropertiesWithoutUndo();

            Tugboat tugboatTr = nmObj.AddComponent<Tugboat>();
            SerializedObject tugSo = new SerializedObject(tugboatTr);
            SerializedProperty tugMaxProp = tugSo.FindProperty("_maximumClients");
            if (tugMaxProp != null) tugMaxProp.intValue = 2;
            SerializedProperty tugPortProp = tugSo.FindProperty("_port");
            if (tugPortProp != null) tugPortProp.intValue = 7770;
            SerializedProperty tugAddrProp = tugSo.FindProperty("_clientAddress");
            if (tugAddrProp != null) tugAddrProp.stringValue = "127.0.0.1";
            tugSo.ApplyModifiedPropertiesWithoutUndo();

            // Bind Multipass._transports = [0: FishySteamworks, 1: Tugboat]
            SerializedObject mpSo = new SerializedObject(multipass);
            SerializedProperty listProp = mpSo.FindProperty("_transports");
            if (listProp != null)
            {
                listProp.arraySize = 2;
                listProp.GetArrayElementAtIndex(0).objectReferenceValue = steamTr;
                listProp.GetArrayElementAtIndex(1).objectReferenceValue = tugboatTr;
            }
            mpSo.ApplyModifiedPropertiesWithoutUndo();

            transportMgr.Transport = multipass;

            SteamLobbyManager lobbyMgr = nmObj.AddComponent<SteamLobbyManager>();
            lobbyMgr.networkManager = nm;
            lobbyMgr.multipass = multipass;
            lobbyMgr.steamTransport = steamTr;
            lobbyMgr.tugboatTransport = tugboatTr;
            lobbyMgr.duelManagerPrefab = duelMgrPrefabNob;
        }

        private static void ConfigureImportedArtTextures()
        {
            if (Directory.Exists("Assets/Art"))
            {
                string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Art" });
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    string lower = path.ToLowerInvariant();
                    TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (ti == null) continue;

                    bool dirty = false;
                    if (lower.EndsWith(".hdr"))
                    {
                        if (ti.sRGBTexture) { ti.sRGBTexture = false; dirty = true; }
                        if (ti.npotScale != TextureImporterNPOTScale.None) { ti.npotScale = TextureImporterNPOTScale.None; dirty = true; }
                        if (ti.wrapMode != TextureWrapMode.Clamp) { ti.wrapMode = TextureWrapMode.Clamp; dirty = true; }
                        if (ti.textureCompression != TextureImporterCompression.Uncompressed) { ti.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
                    }
                    else if (lower.Contains("_nor_") || lower.Contains("normal"))
                    {
                        if (ti.textureType != TextureImporterType.NormalMap)
                        {
                            ti.textureType = TextureImporterType.NormalMap;
                            dirty = true;
                        }
                    }

                    if (dirty) ti.SaveAndReimport();
                }
            }
        }

        private static PostProcessProfile CreateOrUpdatePostProcessProfile()
        {
            PostProcessProfile profile = AssetDatabase.LoadAssetAtPath<PostProcessProfile>(PostProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<PostProcessProfile>();
                AssetDatabase.CreateAsset(profile, PostProfilePath);
            }

            // 1. ACES Filmic Color Grading (grounded CoD contrast, zero blowout)
            if (!profile.TryGetSettings(out ColorGrading cg))
                cg = profile.AddSettings<ColorGrading>();
            cg.enabled.Override(true);
            cg.tonemapper.Override(Tonemapper.ACES);
            cg.postExposure.Override(0.05f);
            cg.contrast.Override(12f);
            cg.saturation.Override(6f);
            cg.temperature.Override(-2f);

            // 2. Clamped Tactical Bloom (only bright HDR sights/tracers glow, zero whiteout)
            if (!profile.TryGetSettings(out Bloom bloom))
                bloom = profile.AddSettings<Bloom>();
            bloom.enabled.Override(true);
            bloom.intensity.Override(0.28f);
            bloom.threshold.Override(2.0f);
            bloom.clamp.Override(4.5f);
            bloom.softKnee.Override(0.4f);

            // 3. Disable PPv2 screen-space AO in Built-in Forward (real 2K PBR _OcclusionMap AO is used on all surfaces!)
            if (profile.TryGetSettings(out AmbientOcclusion ao))
                ao.enabled.Override(false);

            // 4. Subtle Vignette framing
            if (!profile.TryGetSettings(out Vignette vig))
                vig = profile.AddSettings<Vignette>();
            vig.enabled.Override(true);
            vig.intensity.Override(0.18f);
            vig.smoothness.Override(0.40f);

            EditorUtility.SetDirty(profile);
            return profile;
        }

        private static void CreateGlobalPostProcessVolume(PostProcessProfile profile)
        {
            GameObject volObj = new GameObject("PostProcess_GlobalVolume");
            volObj.layer = 0;
            PostProcessVolume vol = volObj.AddComponent<PostProcessVolume>();
            vol.isGlobal = true;
            vol.priority = 1f;
            vol.sharedProfile = profile;
        }

        private static void AttachPostProcessLayer(GameObject camObj)
        {
            PostProcessLayer layer = camObj.AddComponent<PostProcessLayer>();
            string[] guids = AssetDatabase.FindAssets("t:PostProcessResources");
            if (guids.Length > 0)
            {
                PostProcessResources resources = AssetDatabase.LoadAssetAtPath<PostProcessResources>(AssetDatabase.GUIDToAssetPath(guids[0]));
                if (resources != null) layer.Init(resources);
            }

            layer.volumeTrigger = camObj.transform;
            layer.volumeLayer = ~0;
            layer.antialiasingMode = PostProcessLayer.Antialiasing.FastApproximateAntialiasing;
            layer.fastApproximateAntialiasing.fastMode = false;
        }

        private static void WireWarFxPrefabs(CombatVfxLibrary vfx)
        {
            const string wfx = "Assets/JMO Assets/WarFX/_Effects";
            GameObject mf1 = AssetDatabase.LoadAssetAtPath<GameObject>($"{wfx}/MuzzleFlashes/FPS/WFX_MF FPS RIFLE1.prefab");
            GameObject mf2 = AssetDatabase.LoadAssetAtPath<GameObject>($"{wfx}/MuzzleFlashes/FPS/WFX_MF FPS RIFLE2.prefab");
            GameObject mf3 = AssetDatabase.LoadAssetAtPath<GameObject>($"{wfx}/MuzzleFlashes/FPS/WFX_MF FPS RIFLE3.prefab");
            List<GameObject> flashes = new List<GameObject>();
            if (mf1 != null) flashes.Add(mf1);
            if (mf2 != null) flashes.Add(mf2);
            if (mf3 != null) flashes.Add(mf3);
            vfx.muzzleFlashPrefabs = flashes.ToArray();

            vfx.impactConcretePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{wfx}/Bullet Impacts/+ Bullet Hole/Lit/WFX_BImpact Concrete + Hole Lit.prefab");
            vfx.impactMetalPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{wfx}/Bullet Impacts/+ Bullet Hole/Lit/WFX_BImpact Metal + Hole Lit.prefab");
            vfx.impactWoodPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{wfx}/Bullet Impacts/+ Bullet Hole/Lit/WFX_BImpact Wood + Hole Lit.prefab");
            vfx.impactSoftBodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{wfx}/Bullet Impacts/WFX_BImpact SoftBody.prefab");
            vfx.explosionPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{wfx}/Explosions/WFX_Explosion Small.prefab");
        }

        private static void WireRealAudioClips(GameAudio audio)
        {
            // 1. Real Studio Live-Fire CC0 Gunshots & Reloads
            audio.realShotAR = AssetDatabase.LoadAssetAtPath<AudioClip>($"{RealSfxDir}/shot_ar.wav");
            audio.realShotSMG = AssetDatabase.LoadAssetAtPath<AudioClip>($"{RealSfxDir}/shot_smg.wav");
            audio.realShotSG = AssetDatabase.LoadAssetAtPath<AudioClip>($"{RealSfxDir}/shot_sg.wav");
            audio.realShotLMG = AssetDatabase.LoadAssetAtPath<AudioClip>($"{RealSfxDir}/shot_lmg.wav");
            audio.realShotDMR = AssetDatabase.LoadAssetAtPath<AudioClip>($"{RealSfxDir}/shot_dmr.wav");
            audio.realShotSR = AssetDatabase.LoadAssetAtPath<AudioClip>($"{RealSfxDir}/shot_sr.wav");
            audio.realReloadRifle = AssetDatabase.LoadAssetAtPath<AudioClip>($"{RealSfxDir}/reload_rifle.ogg");
            audio.realReloadShotgun = AssetDatabase.LoadAssetAtPath<AudioClip>($"{RealSfxDir}/reload_shotgun.ogg");
            audio.realReloadSniper = AssetDatabase.LoadAssetAtPath<AudioClip>($"{RealSfxDir}/reload_sniper.ogg");

            // 2. Shapeforms Studio Combat SFX (Pro Hitmarker, Metallic Kill Confirm, Ricochets, Explosion, Ambience, Handling)
            const string sf = "Assets/Shapeforms Audio Free Sound Effects";
            audio.customHitmarkerClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sf}/Sci Fi Weapons Cyberpunk Arsenal Preview/AUDIO/BLLTImpt_Hit Marker_07.wav");
            audio.customKillClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sf}/Sci Fi Weapons Cyberpunk Arsenal Preview/AUDIO/DSGNStngr_Kill Confirm Metallic_02.wav");

            List<AudioClip> ricoClips = new List<AudioClip>();
            AudioClip r1 = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sf}/Sci Fi Weapons Cyberpunk Arsenal Preview/AUDIO/BLLTRico_Metallic_11.wav");
            AudioClip r2 = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sf}/Sci Fi Weapons Cyberpunk Arsenal Preview/AUDIO/BLLTRico_Ricochet Metallic_04.wav");
            if (r1 != null) ricoClips.Add(r1);
            if (r2 != null) ricoClips.Add(r2);
            audio.realRicochetClips = ricoClips.ToArray();

            AudioClip sfExp = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sf}/Sci Fi Weapons Cyberpunk Arsenal Preview/AUDIO/EXPLDsgn_Explosion Impact_14.wav");
            audio.realExplosion = sfExp != null ? sfExp : AssetDatabase.LoadAssetAtPath<AudioClip>($"{RealSfxDir}/explosion_real.ogg");

            audio.realCountdownClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sf}/Sci Fi Weapons Cyberpunk Arsenal Preview/AUDIO/UIBeep_Lock On_05.wav");
            audio.realRoundWinClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sf}/Arcane Activations Preview/AUDIO/UI Message Appear 01.wav");
            audio.realRoundLoseClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sf}/Dystopia – Ambience and Drone Preview/AUDIO/SUB_DROP_DEEP.wav");
            audio.realAmbientLoop = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sf}/Dystopia – Ambience and Drone Preview/AUDIO/AMBIENCE_UNDERGROUND_POWER_STATION_LOOP.wav");
            audio.realWeaponEquipClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sf}/Sci Fi Weapons Cyberpunk Arsenal Preview/AUDIO/GUNMech_Arm Weapon Rattle_10.wav");

            // 3. SoundBits Studio SFX (Tactical UI Button Click & Cloth/Gear Slide)
            const string sb = "Assets/SoundBits_FreeSFX_2020";
            audio.realUiClickClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sb}/BSL-Buttons_Switches_005.wav");
            audio.realSlideClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{sb}/JustWhoosh3_Whoosh_Cloth_Leather_Fight_007.wav");

            // 4. Footsteps - Essentials (Concrete/Rock Walk, Sprint, Landing for Player & 3D Enemy Bot!)
            audio.footstepWalkClips = LoadClipsInFolder("Assets/Footsteps - Essentials/Footsteps_Rock/Footsteps_Rock_Walk");
            audio.footstepRunClips = LoadClipsInFolder("Assets/Footsteps - Essentials/Footsteps_Rock/Footsteps_Rock_Run");
            audio.footstepLandClips = LoadClipsInFolder("Assets/Footsteps - Essentials/Footsteps_Rock/Footsteps_Rock_Jump");
        }

        private static AudioClip[] LoadClipsInFolder(string folderPath)
        {
            if (!Directory.Exists(folderPath)) return new AudioClip[0];
            string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { folderPath });
            List<AudioClip> clips = new List<AudioClip>(guids.Length);
            for (int i = 0; i < guids.Length; i++)
            {
                AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guids[i]));
                if (c != null) clips.Add(c);
            }
            return clips.ToArray();
        }

        private static void PlaceRealistic3DProps(Transform arenaRoot)
        {
            Transform propsRoot = new GameObject("Photorealistic_Props").transform;
            propsRoot.SetParent(arenaRoot, false);

            // Prepare PBR materials for each downloaded Poly Haven FBX model
            Material barrierMat = BuildModelPbrMaterial("concrete_road_barrier", 0.08f, 0.25f);
            Material crateMat = BuildModelPbrMaterial("old_military_crate", 0.12f, 0.28f);
            Material ammoMat = BuildModelPbrMaterial("ammo_box", 0.65f, 0.42f);
            Material redBarrelMat = BuildModelPbrMaterial("Barrel_01", 0.48f, 0.48f);
            Material blueBarrelMat = BuildModelPbrMaterial("barrel_03", 0.45f, 0.50f);
            Material lampMat = BuildModelPbrMaterial("caged_hanging_light", 0.72f, 0.55f);

            // 1. Concrete Jersey Road Barriers (auto-normalized to 1.08m tall tactical cover!)
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "JerseyBarrier_S_L", new Vector3(-3.3f, 0f, -8.5f), new Vector3(0f, 12f, 0f), 1.08f, barrierMat, true);
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "JerseyBarrier_S_R", new Vector3(3.3f, 0f, -8.5f), new Vector3(0f, -12f, 0f), 1.08f, barrierMat, true);
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "JerseyBarrier_N_L", new Vector3(-3.3f, 0f, 8.5f), new Vector3(0f, 168f, 0f), 1.08f, barrierMat, true);
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "JerseyBarrier_N_R", new Vector3(3.3f, 0f, 8.5f), new Vector3(0f, -168f, 0f), 1.08f, barrierMat, true);
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "JerseyBarrier_MidW", new Vector3(-6.2f, 0f, 0f), new Vector3(0f, 90f, 0f), 1.08f, barrierMat, true);
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "JerseyBarrier_MidE", new Vector3(6.2f, 0f, 0f), new Vector3(0f, 90f, 0f), 1.08f, barrierMat, true);

            // 2. Military Wooden Weapon Crates (0.65m tall + double stacks on flank corners!)
            SpawnFbxProp(propsRoot, "old_military_crate", "MilCrate_SW_B", new Vector3(-8.4f, 0f, -7.2f), new Vector3(0f, 22f, 0f), 0.65f, crateMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "MilCrate_SW_T", new Vector3(-8.3f, 0.65f, -7.2f), new Vector3(0f, 34f, 0f), 0.65f, crateMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "MilCrate_NE_B", new Vector3(8.4f, 0f, 7.2f), new Vector3(0f, -158f, 0f), 0.65f, crateMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "MilCrate_NE_T", new Vector3(8.3f, 0.65f, 7.2f), new Vector3(0f, -146f, 0f), 0.65f, crateMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "MilCrate_NW", new Vector3(-8.6f, 0f, 6.8f), new Vector3(0f, -35f, 0f), 0.65f, crateMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "MilCrate_SE", new Vector3(8.6f, 0f, -6.8f), new Vector3(0f, 145f, 0f), 0.65f, crateMat, true);

            // 3. Industrial Oil Drums (auto-normalized to realistic 0.96m oil-drum height!)
            SpawnFbxProp(propsRoot, "Barrel_01", "RedBarrel_W1", new Vector3(-10.8f, 0f, 2.2f), new Vector3(0f, 30f, 0f), 0.96f, redBarrelMat, true);
            SpawnFbxProp(propsRoot, "barrel_03", "BlueBarrel_W2", new Vector3(-11.6f, 0f, 1.3f), new Vector3(0f, 110f, 0f), 0.96f, blueBarrelMat, true);
            SpawnFbxProp(propsRoot, "Barrel_01", "RedBarrel_E1", new Vector3(10.8f, 0f, -2.2f), new Vector3(0f, -45f, 0f), 0.96f, redBarrelMat, true);
            SpawnFbxProp(propsRoot, "barrel_03", "BlueBarrel_E2", new Vector3(11.6f, 0f, -1.3f), new Vector3(0f, 70f, 0f), 0.96f, blueBarrelMat, true);
            SpawnFbxProp(propsRoot, "Barrel_01", "RedBarrel_CenterN", new Vector3(2.8f, 0f, 0.9f), new Vector3(0f, 15f, 0f), 0.96f, redBarrelMat, true);
            SpawnFbxProp(propsRoot, "barrel_03", "BlueBarrel_CenterS", new Vector3(-2.8f, 0f, -0.9f), new Vector3(0f, 80f, 0f), 0.96f, blueBarrelMat, true);

            // 4. Military Metal Ammo Boxes (0.36m tall)
            SpawnFbxProp(propsRoot, "ammo_box", "AmmoBox_SpawnS1", new Vector3(-4.2f, 0f, -12.8f), new Vector3(0f, 18f, 0f), 0.36f, ammoMat, false);
            SpawnFbxProp(propsRoot, "ammo_box", "AmmoBox_SpawnS2", new Vector3(-4.8f, 0f, -12.4f), new Vector3(0f, -30f, 0f), 0.36f, ammoMat, false);
            SpawnFbxProp(propsRoot, "ammo_box", "AmmoBox_SpawnN1", new Vector3(4.2f, 0f, 12.8f), new Vector3(0f, 198f, 0f), 0.36f, ammoMat, false);
            SpawnFbxProp(propsRoot, "ammo_box", "AmmoBox_SpawnN2", new Vector3(4.8f, 0f, 12.4f), new Vector3(0f, 150f, 0f), 0.36f, ammoMat, false);

            // 5. Industrial Caged Hanging Lights along the roof beams (0.55m tall)
            for (int z = -10; z <= 10; z += 10)
            {
                SpawnFbxProp(propsRoot, "caged_hanging_light", $"CeilingLamp_W_{z}", new Vector3(-6f, 5.45f, z), Vector3.zero, 0.55f, lampMat, false);
                SpawnFbxProp(propsRoot, "caged_hanging_light", $"CeilingLamp_E_{z}", new Vector3(6f, 5.45f, z), Vector3.zero, 0.55f, lampMat, false);
            }

            // 6. AAA Realistic GILD Weapon Armory Props on Spawn Ammo Crates (if imported)
            SpawnDirectPrefab(propsRoot, "Assets/GILD/FA FPS Weapons - Free/FA M9T/Prefabs/Built-In/FA M9T (Black).prefab", "Armory_M9T_South", new Vector3(-4.2f, 0.37f, -12.8f), new Vector3(0f, 35f, 90f), 1.4f);
            SpawnDirectPrefab(propsRoot, "Assets/GILD/FA FPS Weapons - Free/WF Strongarm/Prefabs/Built-In/WF Strongarm (Black).prefab", "Armory_Knife_South", new Vector3(-4.8f, 0.37f, -12.4f), new Vector3(90f, -20f, 0f), 1.4f);
            SpawnDirectPrefab(propsRoot, "Assets/GILD/FA FPS Weapons - Free/FA Superhawk/Prefabs/Built-In/FA Superhawk.prefab", "Armory_Superhawk_North", new Vector3(4.2f, 0.37f, 12.8f), new Vector3(0f, 215f, 90f), 1.4f);
            SpawnDirectPrefab(propsRoot, "Assets/GILD/FA FPS Weapons - Free/FA Superhawk/Prefabs/Built-In/SH Speedloader.prefab", "Armory_Speedloader_North", new Vector3(4.75f, 0.37f, 12.4f), new Vector3(0f, 20f, 0f), 1.4f);
        }

        private static void SpawnDirectPrefab(Transform parent, string assetPath, string name, Vector3 pos, Vector3 euler, float scale)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null) return;
            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.name = name;
            inst.transform.SetParent(parent, false);
            inst.transform.position = pos;
            inst.transform.rotation = Quaternion.Euler(euler);
            inst.transform.localScale = Vector3.one * scale;
        }

        private static GameObject SpawnFbxProp(
            Transform parent,
            string modelId,
            string instanceName,
            Vector3 position,
            Vector3 eulerRot,
            float targetHeightMeters,
            Material overrideMat,
            bool addBoxCollider)
        {
            string fbxPath = $"{ArtModelsDir}/{modelId}/{modelId}.fbx";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (prefab == null) return null;

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.name = instanceName;
            inst.transform.SetParent(parent, false);
            inst.transform.position = Vector3.zero;
            inst.transform.rotation = Quaternion.Euler(eulerRot);
            inst.transform.localScale = Vector3.one;

            Renderer[] renderers = inst.GetComponentsInChildren<Renderer>();
            if (overrideMat != null)
            {
                for (int i = 0; i < renderers.Length; i++)
                    renderers[i].sharedMaterial = overrideMat;
            }

            // Auto-normalize any cm/mm/m FBX export cleanly to exact real-world meter height & snap base to target Y!
            float appliedScale = 1f;
            if (renderers.Length > 0 && targetHeightMeters > 0.01f)
            {
                Bounds rawBounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    rawBounds.Encapsulate(renderers[i].bounds);

                float rawH = Mathf.Max(0.0005f, rawBounds.size.y);
                appliedScale = targetHeightMeters / rawH;
                inst.transform.localScale = Vector3.one * appliedScale;

                Bounds scaledBounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    scaledBounds.Encapsulate(renderers[i].bounds);

                // Place bottom of bounding box cleanly at position.y
                float yOffset = position.y - scaledBounds.min.y;
                inst.transform.position = new Vector3(position.x, yOffset, position.z);

                if (addBoxCollider)
                {
                    Bounds finalBounds = renderers[0].bounds;
                    for (int i = 1; i < renderers.Length; i++)
                        finalBounds.Encapsulate(renderers[i].bounds);

                    BoxCollider bc = inst.AddComponent<BoxCollider>();
                    bc.center = inst.transform.InverseTransformPoint(finalBounds.center);
                    bc.size = new Vector3(
                        finalBounds.size.x / appliedScale,
                        finalBounds.size.y / appliedScale,
                        finalBounds.size.z / appliedScale);
                }
            }
            else
            {
                inst.transform.position = position;
            }

            return inst;
        }

        private static Material BuildModelPbrMaterial(string modelId, float metallic, float smoothness)
        {
            string texDir = $"{ArtModelsDir}/{modelId}/textures";
            if (!Directory.Exists(texDir)) return null;

            string matPath = $"{MaterialsDir}/Mat_Prop_{modelId}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, matPath);
            }

            Texture2D diff = FindTextureInFolder(texDir, "_diff_");
            Texture2D nor = FindTextureInFolder(texDir, "_nor_");
            Texture2D ao = FindTextureInFolder(texDir, "_ao_");

            mat.color = Color.white;
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Glossiness", smoothness);
            if (diff != null) mat.SetTexture("_MainTex", diff);
            if (nor != null)
            {
                mat.EnableKeyword("_NORMALMAP");
                mat.SetTexture("_BumpMap", nor);
                mat.SetFloat("_BumpScale", 1.0f);
            }
            if (ao != null)
            {
                mat.SetTexture("_OcclusionMap", ao);
                mat.SetFloat("_OcclusionStrength", 0.85f);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material BuildPbrMaterial(
            string matName,
            string polyHavenId,
            Color tint,
            float metallic,
            float smoothness,
            Vector2 tiling,
            float bumpScale = 1.0f,
            Color? emission = null)
        {
            string matPath = $"{MaterialsDir}/{matName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, matPath);
            }

            mat.color = tint;
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Glossiness", smoothness);
            mat.mainTextureScale = tiling;

            string folder = $"{ArtPbrDir}/{polyHavenId}";
            if (Directory.Exists(folder))
            {
                Texture2D diff = FindTextureInFolder(folder, "_diffuse");
                Texture2D nor = FindTextureInFolder(folder, "_nor_");
                Texture2D ao = FindTextureInFolder(folder, "_ao");

                if (diff != null) mat.SetTexture("_MainTex", diff);
                if (nor != null)
                {
                    mat.EnableKeyword("_NORMALMAP");
                    mat.SetTexture("_BumpMap", nor);
                    mat.SetFloat("_BumpScale", bumpScale);
                    mat.SetTextureScale("_BumpMap", tiling);
                }
                if (ao != null)
                {
                    mat.SetTexture("_OcclusionMap", ao);
                    mat.SetFloat("_OcclusionStrength", 0.75f);
                }
            }

            if (emission.HasValue)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission.Value);
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D FindTextureInFolder(string folder, string substringLower)
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { folder });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (path.ToLowerInvariant().Contains(substringLower))
                    return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
            return null;
        }

        private static Material BuildRealisticSkybox(string name)
        {
            string path = $"{MaterialsDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Texture2D hdriTex = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtHdriPath);

            if (hdriTex != null)
            {
                Shader panoShader = Shader.Find("Skybox/Panoramic");
                if (mat == null)
                {
                    mat = new Material(panoShader);
                    AssetDatabase.CreateAsset(mat, path);
                }
                else
                {
                    mat.shader = panoShader;
                }
                mat.SetTexture("_MainTex", hdriTex);
                mat.SetFloat("_Exposure", 0.36f);
                mat.SetFloat("_Rotation", 35f);
                mat.SetColor("_Tint", new Color(0.38f, 0.42f, 0.48f, 1f));
                EditorUtility.SetDirty(mat);
                return mat;
            }

            // Fallback procedural sky
            Shader skyShader = Shader.Find("Skybox/Procedural");
            if (mat == null)
            {
                mat = new Material(skyShader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else mat.shader = skyShader;
            mat.SetColor("_SkyTint", GamePalette.AmbientSky);
            mat.SetColor("_GroundColor", GamePalette.Shadow);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static List<WeaponData> CreateWeaponAssets()
        {
            List<WeaponData> list = new List<WeaponData>();

            GameObject arModel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Weapons/AR/M4_low.fbx");
            Material arPbrMat = BuildOrUpdateM4PbrMaterial();
            GameObject smgModel = CreateOrLoadCleanSmgPrefab("Assets/Art/Weapons/SMG/MP7_CS2.fbx");
            GameObject sgModel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Weapons/SG/M870_Tactical.fbx");
            GameObject holoOptic = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Optics/Holo/exps3_done.fbx");

            // 1. AR — M4A1 (Real M4_low.fbx + Real EOTech EXPS3 Holo!)
            list.Add(SaveWeapon("AR_M4A1", w =>
            {
                w.weaponName = "M4A1 Tactical";
                w.category = WeaponCategory.AR;
                w.shortTag = "AR";
                w.description = "올라운더 돌격소총 · 안정적 반동 & 중거리 교전";
                w.fireMode = FireMode.FullAuto;
                w.damage = 27f;
                w.headshotMultiplier = 1.65f;
                w.fireRateRpm = 700f;
                w.magazineSize = 30;
                w.reloadTime = 1.70f;
                w.pelletsPerShot = 1;
                w.range = 95f;
                w.hipSpreadDeg = 2.4f;
                w.adsSpreadDeg = 0.22f;
                w.adsFov = 54f;
                w.adsSpeed = 12f;
                w.moveSpeedMultiplier = 1.0f;
                w.recoilPitch = 1.25f;
                w.recoilYaw = 0.42f;
                w.recoilKickback = 0.055f;
                w.customGunPrefab = arModel;
                w.customGunMaterial = arPbrMat;
                w.customGunEulerOffset = Vector3.zero;
                w.customGunTargetLength = 0.84f;
                w.hideSubmeshNames = new[] { "derjat_low", "pritzel_low" }; // Hide rear carry handle & front iron sight when optic is mounted!
                w.muzzleHeightRatio = 0.72f;
                w.customOpticPrefab = holoOptic;
                w.customOpticTargetLength = 0.095f;
                w.customOpticEulerOffset = new Vector3(0f, 180f, 0f); // Battery compartment faces forward toward muzzle!
                w.customOpticRailOffset = new Vector3(0f, -0.045f, 0.01f);
                w.customEyeReliefZ = 0.21f;
                w.bodyScale = new Vector3(0.08f, 0.11f, 0.48f);
                w.barrelScale = new Vector3(0.032f, 0.032f, 0.34f);
                w.magScale = new Vector3(0.044f, 0.16f, 0.082f);
                w.hasTopScope = false;
                w.hasDrumMag = false;
                w.hipOffset = new Vector3(0.20f, -0.18f, 0.34f);
                w.adsOffset = new Vector3(0f, -0.145f, 0.34f);
            }));

            // 2. SMG — MP7 (Real MP7_CS2.fbx + Real EOTech EXPS3 Holo!)
            list.Add(SaveWeapon("SMG_MP7", w =>
            {
                w.weaponName = "MP7 Striker";
                w.category = WeaponCategory.SMG;
                w.shortTag = "SMG";
                w.description = "초고연사 기동형 기관단총 · 슬라이딩/근접 특화";
                w.fireMode = FireMode.FullAuto;
                w.damage = 21f;
                w.headshotMultiplier = 1.50f;
                w.fireRateRpm = 920f;
                w.magazineSize = 36;
                w.reloadTime = 1.35f;
                w.pelletsPerShot = 1;
                w.range = 65f;
                w.hipSpreadDeg = 1.65f;
                w.adsSpreadDeg = 0.35f;
                w.adsFov = 60f;
                w.adsSpeed = 16f;
                w.moveSpeedMultiplier = 1.12f;
                w.recoilPitch = 0.95f;
                w.recoilYaw = 0.50f;
                w.recoilKickback = 0.042f;
                w.customGunPrefab = smgModel;
                w.customGunEulerOffset = Vector3.zero;
                w.customGunTargetLength = 0.54f;
                w.hideSubmeshNames = null;
                w.muzzleHeightRatio = 0.78f;
                w.customOpticPrefab = holoOptic;
                w.customOpticTargetLength = 0.085f;
                w.customOpticEulerOffset = new Vector3(0f, 180f, 0f);
                w.customOpticRailOffset = new Vector3(0f, -0.004f, 0.02f); // Flush onto iron-sight-removed flat MP7 rail!
                w.customEyeReliefZ = 0.20f;
                w.bodyScale = new Vector3(0.072f, 0.105f, 0.34f);
                w.barrelScale = new Vector3(0.028f, 0.028f, 0.18f);
                w.magScale = new Vector3(0.038f, 0.18f, 0.055f);
                w.hasTopScope = false;
                w.hasDrumMag = false;
                w.hipOffset = new Vector3(0.20f, -0.19f, 0.36f);
                w.adsOffset = new Vector3(0f, -0.142f, 0.31f);
            }));

            // 3. SG — M870 (Real M870_Tactical.fbx + Real EOTech EXPS3 Holo!)
            list.Add(SaveWeapon("SG_M870", w =>
            {
                w.weaponName = "M870 Breacher";
                w.category = WeaponCategory.SG;
                w.shortTag = "SG";
                w.description = "8발 산탄 폭발 화력 · 근거리 원샷 & 도탄 시너지";
                w.fireMode = FireMode.SemiAuto;
                w.damage = 17f;
                w.headshotMultiplier = 1.35f;
                w.fireRateRpm = 84f;
                w.magazineSize = 6;
                w.reloadTime = 1.95f;
                w.pelletsPerShot = 8;
                w.range = 38f;
                w.hipSpreadDeg = 5.4f;
                w.adsSpreadDeg = 2.8f;
                w.adsFov = 62f;
                w.adsSpeed = 13f;
                w.moveSpeedMultiplier = 1.05f;
                w.recoilPitch = 4.2f;
                w.recoilYaw = 1.1f;
                w.recoilKickback = 0.12f;
                w.customGunPrefab = sgModel;
                w.customGunEulerOffset = new Vector3(-90f, 180f, 0f); // Upright M870: barrel forward (+Z), receiver top (+Y), loading gate down (-Y)
                w.customGunTargetLength = 0.94f;
                w.hideSubmeshNames = null;
                w.muzzleHeightRatio = 0.78f;
                w.customOpticPrefab = holoOptic;
                w.customOpticTargetLength = 0.090f;
                w.customOpticEulerOffset = new Vector3(0f, 180f, 0f);
                w.customOpticRailOffset = new Vector3(0f, -0.022f, -0.04f);
                w.customEyeReliefZ = 0.21f;
                w.bodyScale = new Vector3(0.088f, 0.115f, 0.42f);
                w.barrelScale = new Vector3(0.042f, 0.042f, 0.44f);
                w.magScale = new Vector3(0.04f, 0.04f, 0.04f);
                w.hasTopScope = false;
                w.hasDrumMag = false;
                w.hipOffset = new Vector3(0.21f, -0.18f, 0.36f);
                w.adsOffset = new Vector3(0f, -0.15f, 0.34f);
            }));

            // 4. LMG — M249
            list.Add(SaveWeapon("LMG_M249", w =>
            {
                w.weaponName = "M249 Saw";
                w.category = WeaponCategory.LMG;
                w.shortTag = "LMG";
                w.description = "85발 대용량 제압 화력 · 도탄/관통 탄막 특화";
                w.fireMode = FireMode.FullAuto;
                w.damage = 30f;
                w.headshotMultiplier = 1.55f;
                w.fireRateRpm = 640f;
                w.magazineSize = 85;
                w.reloadTime = 2.85f;
                w.pelletsPerShot = 1;
                w.range = 100f;
                w.hipSpreadDeg = 3.4f;
                w.adsSpreadDeg = 0.38f;
                w.adsFov = 50f;
                w.adsSpeed = 7.5f;
                w.moveSpeedMultiplier = 0.86f;
                w.recoilPitch = 1.45f;
                w.recoilYaw = 0.65f;
                w.recoilKickback = 0.068f;
                w.bodyScale = new Vector3(0.115f, 0.135f, 0.56f);
                w.barrelScale = new Vector3(0.040f, 0.040f, 0.42f);
                w.magScale = new Vector3(0.13f, 0.14f, 0.16f);
                w.hasTopScope = false;
                w.hasDrumMag = true;
                w.hipOffset = new Vector3(0.27f, -0.24f, 0.48f);
                w.adsOffset = new Vector3(0f, -0.165f, 0.35f);
            }));

            // 5. DMR — MK14
            list.Add(SaveWeapon("DMR_MK14", w =>
            {
                w.weaponName = "MK14 EBR";
                w.category = WeaponCategory.DMR;
                w.shortTag = "DMR";
                w.description = "반자동 정밀 지정사수소총 · 높은 단발 피해 & 중배율";
                w.fireMode = FireMode.SemiAuto;
                w.damage = 48f;
                w.headshotMultiplier = 2.0f;
                w.fireRateRpm = 310f;
                w.magazineSize = 15;
                w.reloadTime = 1.85f;
                w.pelletsPerShot = 1;
                w.range = 120f;
                w.hipSpreadDeg = 3.2f;
                w.adsSpreadDeg = 0.08f;
                w.adsFov = 38f;
                w.adsSpeed = 10.5f;
                w.moveSpeedMultiplier = 0.96f;
                w.recoilPitch = 2.3f;
                w.recoilYaw = 0.5f;
                w.recoilKickback = 0.085f;
                w.bodyScale = new Vector3(0.078f, 0.105f, 0.56f);
                w.barrelScale = new Vector3(0.030f, 0.030f, 0.48f);
                w.magScale = new Vector3(0.042f, 0.13f, 0.095f);
                w.hasTopScope = true;
                w.hasDrumMag = false;
                w.hipOffset = new Vector3(0.24f, -0.21f, 0.48f);
                w.adsOffset = new Vector3(0f, -0.148f, 0.32f);
            }));

            // 6. SR — AX-50
            list.Add(SaveWeapon("SR_AX50", w =>
            {
                w.weaponName = "AX-50 Recon";
                w.category = WeaponCategory.SR;
                w.shortTag = "SR";
                w.description = "볼트액션 저격소총 · 헤드샷 원킬 & 스나이퍼 스코프";
                w.fireMode = FireMode.BoltAction;
                w.damage = 84f;
                w.headshotMultiplier = 2.5f;
                w.fireRateRpm = 50f;
                w.magazineSize = 5;
                w.reloadTime = 2.35f;
                w.pelletsPerShot = 1;
                w.range = 160f;
                w.hipSpreadDeg = 5.5f;
                w.adsSpreadDeg = 0.01f;
                w.adsFov = 22f;
                w.adsSpeed = 7.2f;
                w.moveSpeedMultiplier = 0.90f;
                w.useSniperScopeOverlay = true;
                w.recoilPitch = 4.8f;
                w.recoilYaw = 0.7f;
                w.recoilKickback = 0.14f;
                w.bodyScale = new Vector3(0.082f, 0.115f, 0.62f);
                w.barrelScale = new Vector3(0.032f, 0.032f, 0.62f);
                w.magScale = new Vector3(0.046f, 0.12f, 0.11f);
                w.hasTopScope = true;
                w.hasDrumMag = false;
                w.hipOffset = new Vector3(0.25f, -0.22f, 0.50f);
                w.adsOffset = new Vector3(0f, -0.155f, 0.30f);
            }));

            return list;
        }

        private static List<AugmentData> CreateAugmentAssets()
        {
            List<AugmentData> list = new List<AugmentData>();

            list.Add(SaveAugment("Aug_Ricochet", AugmentType.RicochetRounds, "도탄 탄환 (RICOCHET)", "RIC",
                "탄환이 벽에 +2회 튕깁니다.\n벽에 튕길 때마다 피해량이 +25% 증폭됩니다.", GamePalette.Accent));

            list.Add(SaveAugment("Aug_Piercing", AugmentType.PiercingCore, "관통 탄환 (PIERCING)", "PRC",
                "엄폐물과 벽을 1회 관통합니다.\n엄폐물 뒤에 숨은 적을 직접 타격할 수 있습니다.", GamePalette.PlayerTeam));

            list.Add(SaveAugment("Aug_Multishot", AugmentType.Multishot, "확산 사격 (MULTISHOT)", "MLT",
                "발사 시 탄환이 +1발 추가 발사됩니다.\n도탄·샷건·흡혈과 강력한 시너지를 냅니다.", GamePalette.AccentBright));

            list.Add(SaveAugment("Aug_SlideOvercharge", AugmentType.SlideOvercharge, "슬라이드 과충전 (SLIDE)", "SLD",
                "슬라이딩 시 즉시 탄창이 완전 재장전되며\n2.6초간 연사력이 +30% 증가합니다.", GamePalette.HealthGood));

            list.Add(SaveAugment("Aug_QuickdrawRapid", AugmentType.QuickdrawRapid, "퀵드로우 & 속사 (RAPID)", "QDR",
                "연사력 +20%, 조준(ADS) 속도 +40%,\n재장전 시간 -20% 빨라집니다.", GamePalette.PlayerTeam));

            list.Add(SaveAugment("Aug_Vampiric", AugmentType.VampiricRounds, "흡혈 탄환 (VAMPIRIC)", "VMP",
                "적에게 입힌 모든 피해의 25%만큼\n자신의 체력을 즉시 회복합니다.", GamePalette.EnemyTeam));

            list.Add(SaveAugment("Aug_Lightweight", AugmentType.LightweightFrame, "경량화 프레임 (SPEED)", "LGT",
                "이동 속도, 스프린트, 슬라이딩 속도가\n모두 +18% 빨라집니다.", GamePalette.HealthGood));

            return list;
        }

        private static void SetupLighting(Material skyboxMat)
        {
            RenderSettings.skybox = skyboxMat;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.48f, 0.56f);
            RenderSettings.ambientEquatorColor = new Color(0.27f, 0.30f, 0.35f);
            RenderSettings.ambientGroundColor = new Color(0.15f, 0.14f, 0.13f);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 0.82f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.12f, 0.14f, 0.18f);
            RenderSettings.fogDensity = 0.0032f;

            // Key Sun Light (warm-neutral industrial daylight with crisp shadow contrast)
            GameObject keyObj = new GameObject("DirectionalLight_Key");
            Light key = keyObj.AddComponent<Light>();
            key.type = LightType.Directional;
            key.color = new Color(1.0f, 0.94f, 0.86f);
            key.intensity = 1.32f;
            key.shadows = LightShadows.Soft;
            key.shadowStrength = 0.80f;
            key.shadowBias = 0.03f;
            keyObj.transform.rotation = Quaternion.Euler(46f, -34f, 0f);

            DynamicGI.UpdateEnvironment();
        }

        private static void CreatePointLight(Transform parent, string name, Vector3 pos, Color color, float range, float intensity)
        {
            GameObject go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.position = pos;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
        }

        private static void BuildArenaGeometry(
            Transform parent,
            Material floorMat,
            Material floorLaneMat,
            Material wallMat,
            Material coverMat,
            Material trimMat,
            Material ricochetMat,
            Material accentEmissiveMat,
            Material playerZoneMat,
            Material enemyZoneMat)
        {
            // Main floor 26m (X) x 30m (Z)
            CreateBox(parent, "Floor_Main", new Vector3(0f, -0.5f, 0f), new Vector3(26f, 1f, 30f), floorMat);
            CreateBox(parent, "Floor_CenterLane", new Vector3(0f, 0.005f, 0f), new Vector3(6.5f, 0.02f, 28f), floorLaneMat, withCollider: false);
            CreateBox(parent, "Zone_PlayerMarker", new Vector3(0f, 0.015f, -11.5f), new Vector3(7f, 0.02f, 3.2f), playerZoneMat, withCollider: false);
            CreateBox(parent, "Zone_BotMarker", new Vector3(0f, 0.015f, 11.5f), new Vector3(7f, 0.02f, 3.2f), enemyZoneMat, withCollider: false);

            // Outer Perimeter Walls + Baseboard Trim
            CreateBox(parent, "Wall_North", new Vector3(0f, 3.1f, 15.5f), new Vector3(27f, 6.2f, 1f), wallMat);
            CreateBox(parent, "Wall_South", new Vector3(0f, 3.1f, -15.5f), new Vector3(27f, 6.2f, 1f), wallMat);
            CreateBox(parent, "Wall_East", new Vector3(13.5f, 3.1f, 0f), new Vector3(1f, 6.2f, 30f), wallMat);
            CreateBox(parent, "Wall_West", new Vector3(-13.5f, 3.1f, 0f), new Vector3(1f, 6.2f, 30f), wallMat);

            CreateBox(parent, "Trim_North", new Vector3(0f, 0.25f, 14.95f), new Vector3(26f, 0.5f, 0.12f), trimMat, false);
            CreateBox(parent, "Trim_South", new Vector3(0f, 0.25f, -14.95f), new Vector3(26f, 0.5f, 0.12f), trimMat, false);
            CreateBox(parent, "Trim_East", new Vector3(12.95f, 0.25f, 0f), new Vector3(0.12f, 0.5f, 30f), trimMat, false);
            CreateBox(parent, "Trim_West", new Vector3(-12.95f, 0.25f, 0f), new Vector3(0.12f, 0.5f, 30f), trimMat, false);

            // Overhead steel roof beams
            for (int z = -10; z <= 10; z += 5)
            {
                CreateBox(parent, $"RoofBeam_{z}", new Vector3(0f, 6.1f, z), new Vector3(26f, 0.35f, 0.45f), trimMat, false);
            }

            // Center Gunfight Monument
            CreateBox(parent, "Cover_CenterLow", new Vector3(0f, 0.62f, 0f), new Vector3(4.2f, 1.24f, 1.6f), coverMat);
            CreateBox(parent, "Cover_CenterTrim", new Vector3(0f, 1.26f, 0f), new Vector3(4.3f, 0.08f, 1.7f), trimMat, false);
            CreateBox(parent, "Cover_CenterPillar", new Vector3(0f, 1.9f, 0f), new Vector3(1.1f, 3.8f, 1.1f), coverMat);
            CreateBox(parent, "Cover_CenterBeacon", new Vector3(0f, 3.85f, 0f), new Vector3(1.16f, 0.14f, 1.16f), accentEmissiveMat, false);

            // Symmetric Mid-Lane Corrugated Steel Walls (Piercing-friendly thickness)
            CreateCoverWithTrim(parent, "Cover_SW_Wall", new Vector3(-5.2f, 1.25f, -5.8f), new Vector3(3.6f, 2.5f, 0.72f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "Cover_SE_Low", new Vector3(5.2f, 0.72f, -5.8f), new Vector3(3.6f, 1.44f, 0.75f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "Cover_NE_Wall", new Vector3(5.2f, 1.25f, 5.8f), new Vector3(3.6f, 2.5f, 0.72f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "Cover_NW_Low", new Vector3(-5.2f, 0.72f, 5.8f), new Vector3(3.6f, 1.44f, 0.75f), coverMat, trimMat);

            // Spawn Protective Half-Walls
            CreateCoverWithTrim(parent, "Cover_SpawnSouth", new Vector3(0f, 1.05f, -8.5f), new Vector3(3.2f, 2.1f, 0.7f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "Cover_SpawnNorth", new Vector3(0f, 1.05f, 8.5f), new Vector3(3.2f, 2.1f, 0.7f), coverMat, trimMat);

            // Side Flank Steel Containers
            CreateCoverWithTrim(parent, "Crate_WestMid", new Vector3(-9.6f, 0.85f, 0f), new Vector3(1.8f, 1.7f, 2.8f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "Crate_EastMid", new Vector3(9.6f, 0.85f, 0f), new Vector3(1.8f, 1.7f, 2.8f), coverMat, trimMat);

            // 45-Degree Angled RICOCHET STEEL DEFLECTOR PLATES
            CreateRicochetPlate(parent, "RicochetPlate_NW", new Vector3(-11.4f, 1.8f, 12.6f), 45f, ricochetMat, accentEmissiveMat);
            CreateRicochetPlate(parent, "RicochetPlate_NE", new Vector3(11.4f, 1.8f, 12.6f), -45f, ricochetMat, accentEmissiveMat);
            CreateRicochetPlate(parent, "RicochetPlate_SW", new Vector3(-11.4f, 1.8f, -12.6f), -45f, ricochetMat, accentEmissiveMat);
            CreateRicochetPlate(parent, "RicochetPlate_SE", new Vector3(11.4f, 1.8f, -12.6f), 45f, ricochetMat, accentEmissiveMat);
            CreateRicochetPlate(parent, "RicochetPlate_WestSide", new Vector3(-12.2f, 1.8f, -3.5f), 25f, ricochetMat, accentEmissiveMat);
            CreateRicochetPlate(parent, "RicochetPlate_EastSide", new Vector3(12.2f, 1.8f, 3.5f), 25f, ricochetMat, accentEmissiveMat);
        }

        private static void CreateCoverWithTrim(Transform parent, string name, Vector3 pos, Vector3 scale, Material coverMat, Material trimMat)
        {
            CreateBox(parent, name, pos, scale, coverMat);
            CreateBox(parent, name + "_Trim", new Vector3(pos.x, pos.y + scale.y * 0.5f + 0.03f, pos.z),
                new Vector3(scale.x + 0.06f, 0.06f, scale.z + 0.06f), trimMat, false);
        }

        private static void CreateRicochetPlate(Transform parent, string name, Vector3 pos, float yawDeg, Material plateMat, Material stripeMat)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = pos;
            root.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

            GameObject slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slab.name = "Plate";
            slab.transform.SetParent(root.transform, false);
            slab.transform.localScale = new Vector3(4.2f, 3.6f, 0.35f);
            slab.GetComponent<Renderer>().sharedMaterial = plateMat;

            GameObject stripe = GameObject.CreatePrimitive(PrimitiveType.Cube);
            stripe.name = "AccentStrip";
            Object.DestroyImmediate(stripe.GetComponent<Collider>());
            stripe.transform.SetParent(root.transform, false);
            stripe.transform.localPosition = new Vector3(0f, -0.15f, 0f);
            stripe.transform.localScale = new Vector3(4.26f, 0.14f, 0.40f);
            stripe.GetComponent<Renderer>().sharedMaterial = stripeMat;
        }

        private static GameObject CreateBox(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, bool withCollider = true)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!withCollider)
                Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        private static Transform[] CreateWaypoints(Transform parent)
        {
            Vector3[] coords =
            {
                new Vector3(-7.5f, 0.2f, 0f),
                new Vector3(7.5f, 0.2f, 0f),
                new Vector3(-5.0f, 0.2f, 9.0f),
                new Vector3(5.0f, 0.2f, 9.0f),
                new Vector3(-5.0f, 0.2f, -9.0f),
                new Vector3(5.0f, 0.2f, -9.0f),
                new Vector3(0f, 0.2f, 3.6f),
                new Vector3(0f, 0.2f, -3.6f)
            };

            GameObject wpRoot = new GameObject("TacticalWaypoints");
            wpRoot.transform.SetParent(parent, false);
            Transform[] result = new Transform[coords.Length];
            for (int i = 0; i < coords.Length; i++)
            {
                GameObject wp = new GameObject($"WP_{i}");
                wp.transform.SetParent(wpRoot.transform, false);
                wp.transform.position = coords[i];
                result[i] = wp.transform;
            }
            return result;
        }

        private static void BuildOverpass3LaneArena(
            Transform parent,
            Material floorMat,
            Material floorLaneMat,
            Material wallMat,
            Material coverMat,
            Material trimMat,
            Material ricochetMat,
            Material accentEmissiveMat,
            Material playerZoneMat,
            Material enemyZoneMat)
        {
            // Longer 3-Lane Footprint: 36m wide (X: -18..+18) x 56m long (Z: -28..+28)
            CreateBox(parent, "Floor_Main", new Vector3(0f, -0.5f, 0f), new Vector3(36f, 1f, 56f), floorMat);
            CreateBox(parent, "Floor_CenterLaneStrip", new Vector3(0f, 0.005f, 0f), new Vector3(6.8f, 0.02f, 52f), floorLaneMat, false);
            CreateBox(parent, "Floor_LeftLaneStrip", new Vector3(-12.2f, 0.005f, 0f), new Vector3(4.6f, 0.02f, 48f), floorLaneMat, false);
            CreateBox(parent, "Floor_RightLaneStrip", new Vector3(12.2f, 0.005f, 0f), new Vector3(4.6f, 0.02f, 48f), floorLaneMat, false);

            CreateBox(parent, "Zone_PlayerMarker", new Vector3(0f, 0.015f, -24.5f), new Vector3(9f, 0.02f, 3.6f), playerZoneMat, false);
            CreateBox(parent, "Zone_BotMarker", new Vector3(0f, 0.015f, 24.5f), new Vector3(9f, 0.02f, 3.6f), enemyZoneMat, false);

            // Tall Outer Perimeter Walls (8.4m high so the 2nd Floor has generous vertical headroom!)
            CreateBox(parent, "Wall_North", new Vector3(0f, 4.2f, 28.5f), new Vector3(37f, 8.4f, 1f), wallMat);
            CreateBox(parent, "Wall_South", new Vector3(0f, 4.2f, -28.5f), new Vector3(37f, 8.4f, 1f), wallMat);
            CreateBox(parent, "Wall_East", new Vector3(18.5f, 4.2f, 0f), new Vector3(1f, 8.4f, 56f), wallMat);
            CreateBox(parent, "Wall_West", new Vector3(-18.5f, 4.2f, 0f), new Vector3(1f, 8.4f, 56f), wallMat);

            // Baseboard Trim & Overhead Industrial Steel Rafters
            CreateBox(parent, "Trim_North", new Vector3(0f, 0.25f, 27.94f), new Vector3(36f, 0.5f, 0.12f), trimMat, false);
            CreateBox(parent, "Trim_South", new Vector3(0f, 0.25f, -27.94f), new Vector3(36f, 0.5f, 0.12f), trimMat, false);
            CreateBox(parent, "Trim_East", new Vector3(17.94f, 0.25f, 0f), new Vector3(0.12f, 0.5f, 56f), trimMat, false);
            CreateBox(parent, "Trim_West", new Vector3(-17.94f, 0.25f, 0f), new Vector3(0.12f, 0.5f, 56f), trimMat, false);

            for (int z = -20; z <= 20; z += 8)
                CreateBox(parent, $"RoofBeam_{z}", new Vector3(0f, 8.2f, z), new Vector3(36f, 0.42f, 0.52f), trimMat, false);

            // Spawn Protective Half-Walls (prevent instant spawn snipes while keeping all 3 lanes wide open)
            CreateCoverWithTrim(parent, "SpawnCover_South", new Vector3(0f, 1.15f, -20.5f), new Vector3(4.8f, 2.3f, 0.75f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "SpawnCover_North", new Vector3(0f, 1.15f, 20.5f), new Vector3(4.8f, 2.3f, 0.75f), coverMat, trimMat);

            // =========================================================================
            // 3-LANE ARCHITECTURAL DIVIDERS (X = -6.5m & X = +6.5m)
            // Wide 4.8m cross-connector doorways at Z = -15.5, Z = 0, and Z = +15.5!
            // =========================================================================
            float[] dividerXs = { -6.5f, 6.5f };
            for (int d = 0; d < dividerXs.Length; d++)
            {
                float dx = dividerXs[d];
                string side = dx < 0f ? "W" : "E";
                // Near-spawn lane walls (Z: -21.5 to -18.0 -> center -19.75, len 3.5)
                CreateCoverWithTrim(parent, $"LaneDiv_{side}_SouthEnd", new Vector3(dx, 1.8f, -19.75f), new Vector3(0.75f, 3.6f, 3.5f), wallMat, trimMat);
                CreateCoverWithTrim(parent, $"LaneDiv_{side}_NorthEnd", new Vector3(dx, 1.8f, 19.75f), new Vector3(0.75f, 3.6f, 3.5f), wallMat, trimMat);

                // Mid-flank lane walls between Z=-13..-3 and Z=+3..+13 (leave 2F overlook open above 3.4m!)
                CreateCoverWithTrim(parent, $"LaneDiv_{side}_SouthMid", new Vector3(dx, 1.7f, -8.2f), new Vector3(0.75f, 3.4f, 9.6f), wallMat, trimMat);
                CreateCoverWithTrim(parent, $"LaneDiv_{side}_NorthMid", new Vector3(dx, 1.7f, 8.2f), new Vector3(0.75f, 3.4f, 9.6f), wallMat, trimMat);
            }

            // =========================================================================
            // CENTER LANE: GROUND FLOOR UNDERPASS + PLAYABLE 2ND FLOOR OVERPASS (Y=3.40m)
            // =========================================================================
            const float deckTopY = 3.40f;
            const float deckThick = 0.30f;

            // Ground-floor center cover beneath the 2nd floor
            CreateCoverWithTrim(parent, "MidGround_CenterCover", new Vector3(0f, 0.68f, 0f), new Vector3(3.4f, 1.36f, 1.4f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "MidGround_CrateSW", new Vector3(-3.4f, 0.72f, -3.5f), new Vector3(1.6f, 1.44f, 1.6f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "MidGround_CrateNE", new Vector3(3.4f, 0.72f, 3.5f), new Vector3(1.6f, 1.44f, 1.6f), coverMat, trimMat);

            // 2nd Floor Structural Corner Pillars
            CreateBox(parent, "Overpass_Pillar_SW", new Vector3(-5.3f, deckTopY * 0.5f, -5.5f), new Vector3(0.72f, deckTopY, 0.72f), coverMat);
            CreateBox(parent, "Overpass_Pillar_SE", new Vector3(5.3f, deckTopY * 0.5f, -5.5f), new Vector3(0.72f, deckTopY, 0.72f), coverMat);
            CreateBox(parent, "Overpass_Pillar_NW", new Vector3(-5.3f, deckTopY * 0.5f, 5.5f), new Vector3(0.72f, deckTopY, 0.72f), coverMat);
            CreateBox(parent, "Overpass_Pillar_NE", new Vector3(5.3f, deckTopY * 0.5f, 5.5f), new Vector3(0.72f, deckTopY, 0.72f), coverMat);

            // 2nd Floor Main Walkable Platform Deck (11.6m wide x 12.0m long, top at Y = 3.40m)
            CreateBox(parent, "SecondFloor_Deck", new Vector3(0f, deckTopY - deckThick * 0.5f, 0f), new Vector3(11.6f, deckThick, 12.0f), floorLaneMat);
            CreateBox(parent, "SecondFloor_EdgeTrimS", new Vector3(0f, deckTopY - 0.06f, -6.02f), new Vector3(11.7f, 0.14f, 0.14f), accentEmissiveMat, false);
            CreateBox(parent, "SecondFloor_EdgeTrimN", new Vector3(0f, deckTopY - 0.06f, 6.02f), new Vector3(11.7f, 0.14f, 0.14f), accentEmissiveMat, false);

            // Dual Smooth Walkable Ramps up to 2nd Floor (23 deg slope, 3.4m wide, zero lip!)
            CreateWalkableRamp(parent, "Ramp_2F_South", 0f, -14.0f, -6.0f, 0f, deckTopY, 3.4f, 0.30f, floorMat, trimMat, accentEmissiveMat);
            CreateWalkableRamp(parent, "Ramp_2F_North", 0f, 14.0f, 6.0f, 0f, deckTopY, 3.4f, 0.30f, floorMat, trimMat, accentEmissiveMat);

            // 2nd Floor Waist-High Tactical Half-Walls (1.06m tall: crouch to hide, stand to peek ALL 3 lanes!)
            float wall2FY = deckTopY + 0.53f;
            // South & North balcony walls (split cleanly around the 3.4m wide center ramp opening!)
            CreateCoverWithTrim(parent, "SecondFloor_Wall_SL", new Vector3(-3.8f, wall2FY, -5.82f), new Vector3(4.0f, 1.06f, 0.32f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "SecondFloor_Wall_SR", new Vector3(3.8f, wall2FY, -5.82f), new Vector3(4.0f, 1.06f, 0.32f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "SecondFloor_Wall_NL", new Vector3(-3.8f, wall2FY, 5.82f), new Vector3(4.0f, 1.06f, 0.32f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "SecondFloor_Wall_NR", new Vector3(3.8f, wall2FY, 5.82f), new Vector3(4.0f, 1.06f, 0.32f), coverMat, trimMat);

            // West & East balcony overlook half-walls (central chest-high rail overlooking Left & Right lanes, with drop-down openings at ends!)
            CreateCoverWithTrim(parent, "SecondFloor_Overlook_W", new Vector3(-5.64f, wall2FY, 0f), new Vector3(0.32f, 1.06f, 6.4f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "SecondFloor_Overlook_E", new Vector3(5.64f, wall2FY, 0f), new Vector3(0.32f, 1.06f, 6.4f), coverMat, trimMat);

            // 2nd Floor Interior Tactical Headglitch Cover Blocks
            CreateCoverWithTrim(parent, "SecondFloor_Cover_SW", new Vector3(-2.5f, deckTopY + 0.62f, -1.9f), new Vector3(1.9f, 1.24f, 0.65f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "SecondFloor_Cover_NE", new Vector3(2.5f, deckTopY + 0.62f, 1.9f), new Vector3(1.9f, 1.24f, 0.65f), coverMat, trimMat);

            // =========================================================================
            // LEFT LANE (X: -18..-6.5) — LONG-RANGE SNIPER / DMR / AR CORRIDOR
            // =========================================================================
            CreateCoverWithTrim(parent, "LeftLane_Barrier_S", new Vector3(-12.2f, 0.65f, -14.2f), new Vector3(3.2f, 1.30f, 0.72f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "LeftLane_Barrier_N", new Vector3(-12.2f, 0.65f, 14.2f), new Vector3(3.2f, 1.30f, 0.72f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "LeftLane_MidCover_S", new Vector3(-10.2f, 0.90f, -4.5f), new Vector3(2.2f, 1.80f, 1.2f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "LeftLane_MidCover_N", new Vector3(-14.4f, 0.90f, 4.5f), new Vector3(2.2f, 1.80f, 1.2f), coverMat, trimMat);

            // =========================================================================
            // RIGHT LANE (X: +6.5..+18) — CQB WAREHOUSE FLANK ALLEY (SMG / SG / RICOCHET)
            // =========================================================================
            CreateCoverWithTrim(parent, "RightLane_Wall_S", new Vector3(11.4f, 1.35f, -11.5f), new Vector3(3.8f, 2.70f, 0.75f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "RightLane_Wall_Mid", new Vector3(14.2f, 1.35f, 0f), new Vector3(3.8f, 2.70f, 0.80f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "RightLane_Wall_N", new Vector3(11.4f, 1.35f, 11.5f), new Vector3(3.8f, 2.70f, 0.75f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "RightLane_LowBox_S", new Vector3(14.8f, 0.68f, -6.0f), new Vector3(1.8f, 1.36f, 2.2f), coverMat, trimMat);
            CreateCoverWithTrim(parent, "RightLane_LowBox_N", new Vector3(14.8f, 0.68f, 6.0f), new Vector3(1.8f, 1.36f, 2.2f), coverMat, trimMat);

            // =========================================================================
            // 45-DEGREE ANGLED RICOCHET STEEL DEFLECTOR PLATES (All 3 Lanes!)
            // =========================================================================
            CreateRicochetPlate(parent, "Ricochet3L_NW", new Vector3(-16.4f, 1.8f, 25.6f), 45f, ricochetMat, accentEmissiveMat);
            CreateRicochetPlate(parent, "Ricochet3L_NE", new Vector3(16.4f, 1.8f, 25.6f), -45f, ricochetMat, accentEmissiveMat);
            CreateRicochetPlate(parent, "Ricochet3L_SW", new Vector3(-16.4f, 1.8f, -25.6f), -45f, ricochetMat, accentEmissiveMat);
            CreateRicochetPlate(parent, "Ricochet3L_SE", new Vector3(16.4f, 1.8f, -25.6f), 45f, ricochetMat, accentEmissiveMat);
            CreateRicochetPlate(parent, "Ricochet3L_WestMid", new Vector3(-17.3f, 1.8f, 0f), 90f, ricochetMat, accentEmissiveMat);
            CreateRicochetPlate(parent, "Ricochet3L_EastMid", new Vector3(17.3f, 1.8f, 0f), 90f, ricochetMat, accentEmissiveMat);

            // Dedicated Architectural Lighting for the 3-Lane + 2nd Floor Map
            CreatePointLight(parent, "Light3L_PlayerSpawn", new Vector3(0f, 4.4f, -24.0f), GamePalette.PlayerTeam, 15f, 1.25f);
            CreatePointLight(parent, "Light3L_BotSpawn", new Vector3(0f, 4.4f, 24.0f), GamePalette.EnemyTeam, 15f, 1.25f);
            CreatePointLight(parent, "Light3L_Underpass", new Vector3(0f, 2.9f, 0f), new Color(0.82f, 0.90f, 1.0f), 14f, 1.15f);
            CreatePointLight(parent, "Light3L_SecondFloorDeck", new Vector3(0f, 6.8f, 0f), new Color(1.0f, 0.91f, 0.76f), 20f, 1.45f);
            CreatePointLight(parent, "Light3L_LeftLane", new Vector3(-12.2f, 5.8f, 0f), new Color(0.92f, 0.95f, 1.0f), 20f, 1.05f);
            CreatePointLight(parent, "Light3L_RightLane", new Vector3(12.2f, 5.8f, 0f), new Color(1.0f, 0.90f, 0.78f), 20f, 1.05f);
        }

        private static void CreateWalkableRamp(
            Transform parent,
            string name,
            float xCenter,
            float zStart,
            float zEnd,
            float yStart,
            float yEnd,
            float width,
            float thickness,
            Material rampMat,
            Material trimMat,
            Material accentMat)
        {
            float dz = zEnd - zStart;
            float dy = yEnd - yStart;
            float run = Mathf.Abs(dz);
            float rise = dy;
            float length = Mathf.Sqrt(run * run + rise * rise);
            float slopeDeg = Mathf.Atan2(rise, run) * Mathf.Rad2Deg;

            // Unity left-handed X rotation: -slopeDeg tilts +Z upward; +slopeDeg tilts -Z upward
            float pitchX = dz > 0f ? -slopeDeg : slopeDeg;
            Quaternion rot = Quaternion.Euler(pitchX, 0f, 0f);
            Vector3 upNormal = rot * Vector3.up;
            Vector3 topMid = new Vector3(xCenter, (yStart + yEnd) * 0.5f, (zStart + zEnd) * 0.5f);

            GameObject ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ramp.name = name;
            ramp.transform.SetParent(parent, false);
            ramp.transform.position = topMid - upNormal * (thickness * 0.5f);
            ramp.transform.rotation = rot;
            ramp.transform.localScale = new Vector3(width, thickness, length);
            ramp.GetComponent<Renderer>().sharedMaterial = rampMat;

            // Visual side curb rails along ramp edges (non-colliding so CharacterController never snags!)
            float railOffset = width * 0.5f + 0.06f;
            for (int side = -1; side <= 1; side += 2)
            {
                GameObject curb = GameObject.CreatePrimitive(PrimitiveType.Cube);
                curb.name = $"{name}_Curb_{(side < 0 ? "L" : "R")}";
                Object.DestroyImmediate(curb.GetComponent<Collider>());
                curb.transform.SetParent(parent, false);
                curb.transform.position = topMid + new Vector3(side * railOffset, 0.14f, 0f);
                curb.transform.rotation = rot;
                curb.transform.localScale = new Vector3(0.12f, 0.34f, length);
                curb.GetComponent<Renderer>().sharedMaterial = trimMat;

                GameObject strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
                strip.name = $"{name}_Glow_{(side < 0 ? "L" : "R")}";
                Object.DestroyImmediate(strip.GetComponent<Collider>());
                strip.transform.SetParent(parent, false);
                strip.transform.position = topMid + new Vector3(side * railOffset, 0.32f, 0f);
                strip.transform.rotation = rot;
                strip.transform.localScale = new Vector3(0.14f, 0.05f, length);
                strip.GetComponent<Renderer>().sharedMaterial = accentMat;
            }
        }

        private static void PlaceOverpass3LaneProps(Transform parent)
        {
            Transform propsRoot = new GameObject("Photorealistic_3D_Props_3Lane").transform;
            propsRoot.SetParent(parent, false);

            Material barrierMat = BuildModelPbrMaterial("concrete_road_barrier", 0.05f, 0.25f);
            Material crateMat = BuildModelPbrMaterial("old_military_crate", 0.10f, 0.28f);
            Material redBarrelMat = BuildModelPbrMaterial("Barrel_01", 0.45f, 0.48f);
            Material blueBarrelMat = BuildModelPbrMaterial("barrel_03", 0.42f, 0.46f);
            Material ammoMat = BuildModelPbrMaterial("ammo_box", 0.58f, 0.42f);
            Material lampMat = BuildModelPbrMaterial("caged_hanging_light", 0.65f, 0.55f);

            // Spawn flank Jersey Barriers
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "Barrier3L_SL", new Vector3(-5.2f, 0f, -21.0f), new Vector3(0f, 15f, 0f), 1.08f, barrierMat, true);
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "Barrier3L_SR", new Vector3(5.2f, 0f, -21.0f), new Vector3(0f, -15f, 0f), 1.08f, barrierMat, true);
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "Barrier3L_NL", new Vector3(-5.2f, 0f, 21.0f), new Vector3(0f, 165f, 0f), 1.08f, barrierMat, true);
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "Barrier3L_NR", new Vector3(5.2f, 0f, 21.0f), new Vector3(0f, -165f, 0f), 1.08f, barrierMat, true);

            // Left Sniper Corridor Props (Concrete roadblocks + crates)
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "Barrier3L_WestMidS", new Vector3(-14.6f, 0f, -8.5f), new Vector3(0f, 8f, 0f), 1.08f, barrierMat, true);
            SpawnFbxProp(propsRoot, "concrete_road_barrier", "Barrier3L_WestMidN", new Vector3(-9.8f, 0f, 8.5f), new Vector3(0f, -172f, 0f), 1.08f, barrierMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "Crate3L_WestCornerS", new Vector3(-16.0f, 0f, -18.5f), new Vector3(0f, 22f, 0f), 0.72f, crateMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "Crate3L_WestCornerN", new Vector3(-16.0f, 0f, 18.5f), new Vector3(0f, -158f, 0f), 0.72f, crateMat, true);

            // Right CQB Alley Props (Oil drums & stacked weapon crates)
            SpawnFbxProp(propsRoot, "Barrel_01", "RedBarrel3L_E1", new Vector3(9.4f, 0f, -6.5f), new Vector3(0f, 25f, 0f), 0.96f, redBarrelMat, true);
            SpawnFbxProp(propsRoot, "barrel_03", "BlueBarrel3L_E2", new Vector3(10.3f, 0f, -5.7f), new Vector3(0f, 100f, 0f), 0.96f, blueBarrelMat, true);
            SpawnFbxProp(propsRoot, "Barrel_01", "RedBarrel3L_E3", new Vector3(9.4f, 0f, 6.5f), new Vector3(0f, -40f, 0f), 0.96f, redBarrelMat, true);
            SpawnFbxProp(propsRoot, "barrel_03", "BlueBarrel3L_E4", new Vector3(10.3f, 0f, 5.7f), new Vector3(0f, 65f, 0f), 0.96f, blueBarrelMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "Crate3L_EastS_B", new Vector3(15.6f, 0f, -17.5f), new Vector3(0f, -18f, 0f), 0.70f, crateMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "Crate3L_EastS_T", new Vector3(15.5f, 0.70f, -17.5f), new Vector3(0f, -5f, 0f), 0.70f, crateMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "Crate3L_EastN_B", new Vector3(15.6f, 0f, 17.5f), new Vector3(0f, 162f, 0f), 0.70f, crateMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "Crate3L_EastN_T", new Vector3(15.5f, 0.70f, 17.5f), new Vector3(0f, 175f, 0f), 0.70f, crateMat, true);

            // 2nd Floor Command Deck Props (Y = 3.40m!)
            SpawnFbxProp(propsRoot, "ammo_box", "Ammo2F_W", new Vector3(-4.2f, 3.40f, 0.6f), new Vector3(0f, 14f, 0f), 0.38f, ammoMat, false);
            SpawnFbxProp(propsRoot, "ammo_box", "Ammo2F_E", new Vector3(4.2f, 3.40f, -0.6f), new Vector3(0f, -166f, 0f), 0.38f, ammoMat, false);
            SpawnFbxProp(propsRoot, "old_military_crate", "Crate2F_SE", new Vector3(4.3f, 3.40f, -4.4f), new Vector3(0f, -24f, 0f), 0.65f, crateMat, true);
            SpawnFbxProp(propsRoot, "old_military_crate", "Crate2F_NW", new Vector3(-4.3f, 3.40f, 4.4f), new Vector3(0f, 156f, 0f), 0.65f, crateMat, true);

            // Overhead Industrial Caged Hanging Lights
            for (int z = -16; z <= 16; z += 16)
            {
                SpawnFbxProp(propsRoot, "caged_hanging_light", $"Lamp3L_W_{z}", new Vector3(-12.2f, 7.55f, z), Vector3.zero, 0.60f, lampMat, false);
                SpawnFbxProp(propsRoot, "caged_hanging_light", $"Lamp3L_C_{z}", new Vector3(0f, 7.55f, z), Vector3.zero, 0.60f, lampMat, false);
                SpawnFbxProp(propsRoot, "caged_hanging_light", $"Lamp3L_E_{z}", new Vector3(12.2f, 7.55f, z), Vector3.zero, 0.60f, lampMat, false);
            }
        }

        private static Transform[] CreateOverpass3LaneWaypoints(Transform parent)
        {
            Vector3[] coords =
            {
                // Left Lane (Sniper Corridor)
                new Vector3(-12.2f, 0.2f, -18.0f),
                new Vector3(-12.2f, 0.2f, 0f),
                new Vector3(-12.2f, 0.2f, 18.0f),
                // Right Lane (CQB Alley)
                new Vector3(12.2f, 0.2f, -18.0f),
                new Vector3(11.0f, 0.2f, 0f),
                new Vector3(12.2f, 0.2f, 18.0f),
                // Center Lane Ground & Cross-Connectors
                new Vector3(-4.2f, 0.2f, -15.5f),
                new Vector3(4.2f, 0.2f, 15.5f),
                new Vector3(0f, 0.2f, -14.8f),  // South 2F ramp entry
                new Vector3(0f, 0.2f, 14.8f),   // North 2F ramp entry
                // Walkable Ramps & 2nd Floor Command Overpass (Y = 3.6f!)
                new Vector3(0f, 1.9f, -9.8f),   // Mid South ramp
                new Vector3(0f, 1.9f, 9.8f),    // Mid North ramp
                new Vector3(-2.2f, 3.6f, 1.2f), // 2nd Floor West overlook
                new Vector3(2.2f, 3.6f, -1.2f)  // 2nd Floor East overlook
            };

            GameObject wpRoot = new GameObject("TacticalWaypoints_3Lane");
            wpRoot.transform.SetParent(parent, false);
            Transform[] result = new Transform[coords.Length];
            for (int i = 0; i < coords.Length; i++)
            {
                GameObject wp = new GameObject($"WP3L_{i}");
                wp.transform.SetParent(wpRoot.transform, false);
                wp.transform.position = coords[i];
                result[i] = wp.transform;
            }
            return result;
        }

        private static GameObject CreateOrLoadCleanSmgPrefab(string sourceFbxPath)
        {
            GameObject srcFbx = AssetDatabase.LoadAssetAtPath<GameObject>(sourceFbxPath);
            if (srcFbx == null) return null;

            const string cleanMeshPath = "Assets/Art/Weapons/SMG/MP7_NoIronSights_Mesh.asset";
            const string cleanPrefabPath = "Assets/Art/Weapons/SMG/MP7_NoIronSights.prefab";

            MeshFilter srcMf = srcFbx.GetComponentInChildren<MeshFilter>();
            if (srcMf == null || srcMf.sharedMesh == null) return srcFbx;

            Mesh srcMesh = srcMf.sharedMesh;
            Vector3[] verts = srcMesh.vertices;
            int[] oldTris = srcMesh.triangles;

            // Remove protruding flip-up iron sight triangles above the flat Picatinny rail (Y > 0.0885)
            // and compact vertices so Mesh.bounds reflects ONLY the clean flat-top rail!
            List<int> keptTris = new List<int>(oldTris.Length);
            Dictionary<int, int> remap = new Dictionary<int, int>(verts.Length);
            List<Vector3> newVerts = new List<Vector3>(verts.Length);
            Vector3[] oldNorms = srcMesh.normals;
            Vector4[] oldTangs = srcMesh.tangents;
            Vector2[] oldUvs = srcMesh.uv;
            List<Vector3> newNorms = oldNorms != null && oldNorms.Length == verts.Length ? new List<Vector3>(verts.Length) : null;
            List<Vector4> newTangs = oldTangs != null && oldTangs.Length == verts.Length ? new List<Vector4>(verts.Length) : null;
            List<Vector2> newUvs = oldUvs != null && oldUvs.Length == verts.Length ? new List<Vector2>(verts.Length) : null;

            for (int i = 0; i < oldTris.Length; i += 3)
            {
                int i0 = oldTris[i], i1 = oldTris[i + 1], i2 = oldTris[i + 2];
                float maxY = Mathf.Max(verts[i0].y, Mathf.Max(verts[i1].y, verts[i2].y));
                if (maxY <= 0.0885f)
                {
                    int[] idx = { i0, i1, i2 };
                    for (int k = 0; k < 3; k++)
                    {
                        int oldIdx = idx[k];
                        if (!remap.TryGetValue(oldIdx, out int newIdx))
                        {
                            newIdx = newVerts.Count;
                            remap[oldIdx] = newIdx;
                            newVerts.Add(verts[oldIdx]);
                            if (newNorms != null) newNorms.Add(oldNorms[oldIdx]);
                            if (newTangs != null) newTangs.Add(oldTangs[oldIdx]);
                            if (newUvs != null) newUvs.Add(oldUvs[oldIdx]);
                        }
                        keptTris.Add(newIdx);
                    }
                }
            }

            Mesh cleanMesh = AssetDatabase.LoadAssetAtPath<Mesh>(cleanMeshPath);
            if (cleanMesh == null)
            {
                cleanMesh = new Mesh { name = "MP7_NoIronSights" };
                AssetDatabase.CreateAsset(cleanMesh, cleanMeshPath);
            }
            cleanMesh.Clear();
            cleanMesh.indexFormat = newVerts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            cleanMesh.SetVertices(newVerts);
            if (newNorms != null) cleanMesh.SetNormals(newNorms);
            if (newTangs != null) cleanMesh.SetTangents(newTangs);
            if (newUvs != null) cleanMesh.SetUVs(0, newUvs);
            cleanMesh.SetTriangles(keptTris, 0);
            cleanMesh.RecalculateBounds();
            EditorUtility.SetDirty(cleanMesh);

            GameObject temp = Object.Instantiate(srcFbx);
            temp.name = "MP7_NoIronSights";
            MeshFilter tempMf = temp.GetComponentInChildren<MeshFilter>();
            if (tempMf != null) tempMf.sharedMesh = cleanMesh;

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(temp, cleanPrefabPath);
            Object.DestroyImmediate(temp);
            return prefab;
        }

        private static GunsmithPreview BuildGunsmithStage(WeaponController refWeaponCtrl, Material wallMat)
        {
            GameObject stageRoot = new GameObject("GunsmithStage");
            stageRoot.transform.position = new Vector3(0f, 30f, 0f);

            // Dark enclosed studio alcove so the rotating 3D gun pops crisply with zero background clutter
            CreateBox(stageRoot.transform, "Backdrop_Back", new Vector3(0f, 30f, 2.2f), new Vector3(6f, 4f, 0.2f), wallMat, false);
            CreateBox(stageRoot.transform, "Backdrop_Floor", new Vector3(0f, 28.6f, 0.5f), new Vector3(6f, 0.2f, 4f), wallMat, false);

            GameObject pedestal = new GameObject("WeaponPedestal");
            pedestal.transform.SetParent(stageRoot.transform, false);
            pedestal.transform.localPosition = new Vector3(0f, 0f, 0f);

            // 3-Point Studio Lighting (Key, Cool Rim, Warm Fill)
            CreateStageLight(stageRoot.transform, "GS_KeyLight", new Vector3(1.6f, 1.4f, -1.8f), new Color(1f, 0.96f, 0.90f), 8f, 2.2f);
            CreateStageLight(stageRoot.transform, "GS_RimLight", new Vector3(-1.5f, 1.1f, 1.4f), GamePalette.PlayerTeam, 7f, 2.0f);
            CreateStageLight(stageRoot.transform, "GS_FillLight", new Vector3(-1.8f, -0.6f, -1.5f), GamePalette.Accent, 7f, 1.0f);

            GameObject camObj = new GameObject("GunsmithCamera");
            camObj.transform.SetParent(stageRoot.transform, false);
            camObj.transform.localPosition = new Vector3(0f, 0.12f, -1.18f);
            camObj.transform.LookAt(pedestal.transform.position + new Vector3(0f, 0.04f, 0f));

            Camera cam = camObj.AddComponent<Camera>();
            cam.fieldOfView = 42f;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 20f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.10f, 0.13f, 1f);
            camObj.AddComponent<AudioListener>();
            camObj.SetActive(false);

            GunsmithPreview preview = stageRoot.AddComponent<GunsmithPreview>();
            preview.previewCamera = cam;
            preview.weaponPedestal = pedestal.transform;
            preview.referenceWeaponController = refWeaponCtrl;
            return preview;
        }

        private static void CreateStageLight(Transform parent, string name, Vector3 localPos, Color color, float range, float intensity)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
        }

        private static FPSMotor BuildPlayerRig(
            Vector3 spawnPos,
            Quaternion spawnRot,
            Material gunDarkMat,
            Material gunMidMat,
            Material gunPolymerMat,
            Material gunRailMat,
            GameObject sharedEotechPrefab,
            out HealthComponent health,
            out WeaponController weaponCtrl,
            out AugmentLoadout augLoadout)
        {
            GameObject player = new GameObject("Player");
            player.transform.position = spawnPos;
            player.transform.rotation = spawnRot;

            CharacterController cc = player.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.radius = 0.38f;
            cc.center = new Vector3(0f, 0.9f, 0f);
            cc.stepOffset = 0.35f;

            health = player.AddComponent<HealthComponent>();
            health.isPlayer = true;
            health.SetMaxHealth(200f);
            augLoadout = player.AddComponent<AugmentLoadout>();
            weaponCtrl = player.AddComponent<WeaponController>();
            weaponCtrl.ownerHealth = health;
            weaponCtrl.augmentLoadout = augLoadout;
            weaponCtrl.isLocalPlayer = true;
            weaponCtrl.gunDarkMat = gunDarkMat;
            weaponCtrl.gunMidMat = gunMidMat;
            weaponCtrl.gunPolymerMat = gunPolymerMat;
            weaponCtrl.gunRailMat = gunRailMat;
            weaponCtrl.sharedEotechPrefab = sharedEotechPrefab;

            GameObject bodyHbObj = new GameObject("PlayerBodyHitbox");
            bodyHbObj.transform.SetParent(player.transform, false);
            CapsuleCollider bodyCol = bodyHbObj.AddComponent<CapsuleCollider>();
            bodyCol.isTrigger = true;
            bodyCol.radius = 0.40f;
            bodyCol.height = 1.35f;
            bodyCol.center = new Vector3(0f, 0.72f, 0f);
            Hitbox bodyHb = bodyHbObj.AddComponent<Hitbox>();
            bodyHb.owner = health;
            bodyHb.isHeadshot = false;

            GameObject headHbObj = new GameObject("PlayerHeadHitbox");
            headHbObj.transform.SetParent(player.transform, false);
            SphereCollider headCol = headHbObj.AddComponent<SphereCollider>();
            headCol.isTrigger = true;
            headCol.radius = 0.24f;
            headCol.center = new Vector3(0f, 1.58f, 0f);
            Hitbox headHb = headHbObj.AddComponent<Hitbox>();
            headHb.owner = health;
            headHb.isHeadshot = true;

            GameObject camPivot = new GameObject("CameraPivot");
            camPivot.transform.SetParent(player.transform, false);
            camPivot.transform.localPosition = new Vector3(0f, 1.56f, 0f);

            GameObject camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            camObj.transform.SetParent(camPivot.transform, false);
            Camera cam = camObj.AddComponent<Camera>();
            cam.fieldOfView = 82f;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            cam.nearClipPlane = 0.04f;
            cam.farClipPlane = 200f;
            camObj.AddComponent<AudioListener>();

            GameObject vmMount = new GameObject("ViewModelMount");
            vmMount.transform.SetParent(camObj.transform, false);
            weaponCtrl.viewModelMount = vmMount.transform;
            camObj.SetActive(false); // Activated when match starts; TitleOrbitCamera starts active with its own AudioListener

            FPSMotor motor = player.AddComponent<FPSMotor>();
            motor.playerCamera = cam;
            motor.cameraPivot = camPivot.transform;
            motor.weaponController = weaponCtrl;
            motor.augmentLoadout = augLoadout;
            motor.healthComponent = health;

            return motor;
        }

        private static DuelBotAI BuildBotRig(
            Vector3 spawnPos,
            Quaternion spawnRot,
            Material bodyMat,
            Material armorMat,
            Material visorMat,
            Transform playerTransform,
            Transform[] waypoints,
            out HealthComponent health,
            out WeaponController weaponCtrl,
            out AugmentLoadout augLoadout)
        {
            GameObject bot = new GameObject("DuelBot");
            bot.transform.position = spawnPos;
            bot.transform.rotation = spawnRot;

            CharacterController cc = bot.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.radius = 0.40f;
            cc.center = new Vector3(0f, 0.9f, 0f);

            health = bot.AddComponent<HealthComponent>();
            health.isPlayer = false;
            health.SetMaxHealth(200f);
            augLoadout = bot.AddComponent<AugmentLoadout>();
            weaponCtrl = bot.AddComponent<WeaponController>();
            weaponCtrl.ownerHealth = health;
            weaponCtrl.augmentLoadout = augLoadout;
            weaponCtrl.isLocalPlayer = false;

            // Clean, gap-free dedicated Head & Body Hitboxes (exact CoD readability, zero CharacterController interference)
            GameObject botBodyHbObj = new GameObject("BotBodyHitbox");
            botBodyHbObj.transform.SetParent(bot.transform, false);
            CapsuleCollider botBodyCol = botBodyHbObj.AddComponent<CapsuleCollider>();
            botBodyCol.isTrigger = true;
            botBodyCol.radius = 0.44f;
            botBodyCol.height = 1.36f;
            botBodyCol.center = new Vector3(0f, 0.68f, 0f);
            Hitbox botBodyHb = botBodyHbObj.AddComponent<Hitbox>();
            botBodyHb.owner = health;
            botBodyHb.isHeadshot = false;

            GameObject botHeadHbObj = new GameObject("BotHeadHitbox");
            botHeadHbObj.transform.SetParent(bot.transform, false);
            SphereCollider botHeadCol = botHeadHbObj.AddComponent<SphereCollider>();
            botHeadCol.isTrigger = true;
            botHeadCol.radius = 0.27f;
            botHeadCol.center = new Vector3(0f, 1.59f, 0f);
            Hitbox botHeadHb = botHeadHbObj.AddComponent<Hitbox>();
            botHeadHb.owner = health;
            botHeadHb.isHeadshot = true;

            GameObject visual = new GameObject("BotVisuals");
            visual.transform.SetParent(bot.transform, false);

            CreateBotVisualPart(visual.transform, "LegL", PrimitiveType.Capsule, new Vector3(-0.16f, 0.42f, 0f), new Vector3(0.18f, 0.42f, 0.18f), armorMat);
            CreateBotVisualPart(visual.transform, "LegR", PrimitiveType.Capsule, new Vector3(0.16f, 0.42f, 0f), new Vector3(0.18f, 0.42f, 0.18f), armorMat);
            CreateBotVisualPart(visual.transform, "Torso", PrimitiveType.Cube, new Vector3(0f, 1.06f, 0f), new Vector3(0.52f, 0.62f, 0.30f), bodyMat);
            CreateBotVisualPart(visual.transform, "ChestRig", PrimitiveType.Cube, new Vector3(0f, 1.08f, 0.04f), new Vector3(0.46f, 0.44f, 0.32f), armorMat);
            CreateBotVisualPart(visual.transform, "ShoulderL", PrimitiveType.Sphere, new Vector3(-0.34f, 1.28f, 0f), new Vector3(0.22f, 0.22f, 0.22f), bodyMat);
            CreateBotVisualPart(visual.transform, "ShoulderR", PrimitiveType.Sphere, new Vector3(0.34f, 1.28f, 0f), new Vector3(0.22f, 0.22f, 0.22f), bodyMat);
            CreateBotVisualPart(visual.transform, "Head", PrimitiveType.Sphere, new Vector3(0f, 1.58f, 0f), new Vector3(0.36f, 0.38f, 0.36f), bodyMat);

            GameObject visor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visor.name = "Visor";
            Object.DestroyImmediate(visor.GetComponent<Collider>());
            visor.transform.SetParent(visual.transform, false);
            visor.transform.localPosition = new Vector3(0f, 1.60f, 0.16f);
            visor.transform.localScale = new Vector3(0.28f, 0.10f, 0.10f);
            visor.GetComponent<Renderer>().sharedMaterial = visorMat;

            GameObject gun = GameObject.CreatePrimitive(PrimitiveType.Cube);
            gun.name = "BotWeaponProp";
            Object.DestroyImmediate(gun.GetComponent<Collider>());
            gun.transform.SetParent(visual.transform, false);
            gun.transform.localPosition = new Vector3(0.28f, 1.14f, 0.42f);
            gun.transform.localScale = new Vector3(0.08f, 0.11f, 0.72f);
            gun.GetComponent<Renderer>().sharedMaterial = armorMat;

            GameObject muzzle = new GameObject("BotMuzzle");
            muzzle.transform.SetParent(gun.transform, false);
            muzzle.transform.localPosition = new Vector3(0f, 0f, 0.55f);
            weaponCtrl.worldMuzzleFallback = muzzle.transform;

            GameObject eyePoint = new GameObject("EyePoint");
            eyePoint.transform.SetParent(bot.transform, false);
            eyePoint.transform.localPosition = new Vector3(0f, 1.54f, 0.22f);

            DuelBotAI ai = bot.AddComponent<DuelBotAI>();
            ai.targetPlayer = playerTransform;
            ai.eyePoint = eyePoint.transform;
            ai.visualRoot = visual.transform;
            ai.weaponController = weaponCtrl;
            ai.healthComponent = health;
            ai.augmentLoadout = augLoadout;
            ai.tacticalWaypoints = waypoints;

            return ai;
        }

        private static void CreateBotVisualPart(
            Transform parent,
            string name,
            PrimitiveType type,
            Vector3 localPos,
            Vector3 scale,
            Material mat)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localScale = scale;
            part.GetComponent<Renderer>().sharedMaterial = mat;

            Collider col = part.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
        }

        private static WeaponData SaveWeapon(string assetName, System.Action<WeaponData> configure)
        {
            string path = $"{WeaponsDir}/{assetName}.asset";
            WeaponData existing = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
            if (existing == null)
            {
                existing = ScriptableObject.CreateInstance<WeaponData>();
                AssetDatabase.CreateAsset(existing, path);
            }
            configure(existing);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        private static AugmentData SaveAugment(string assetName, AugmentType type, string displayName, string code, string desc, Color accent)
        {
            string path = $"{AugmentsDir}/{assetName}.asset";
            AugmentData existing = AssetDatabase.LoadAssetAtPath<AugmentData>(path);
            if (existing == null)
            {
                existing = ScriptableObject.CreateInstance<AugmentData>();
                AssetDatabase.CreateAsset(existing, path);
            }
            existing.augmentType = type;
            existing.displayName = displayName;
            existing.badgeCode = code;
            existing.description = desc;
            existing.accentColor = accent;
            EditorUtility.SetDirty(existing);
            return existing;
        }

        private static Material SaveMaterial(string name, Color color, float metallic, float smoothness, Color? emission = null)
        {
            string path = $"{MaterialsDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = GamePalette.CreateStandardMaterial(name, color, metallic, smoothness, emission);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.color = color;
                mat.SetFloat("_Metallic", metallic);
                mat.SetFloat("_Glossiness", smoothness);
                if (emission.HasValue)
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", emission.Value);
                }
                else
                {
                    mat.DisableKeyword("_EMISSION");
                }
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static void EnsureDir(string unityPath)
        {
            if (!Directory.Exists(unityPath))
                Directory.CreateDirectory(unityPath);
        }
    }
}
#endif
