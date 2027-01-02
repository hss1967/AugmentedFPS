using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using AugmentedFPS.Combat;
using AugmentedFPS.Core;
using AugmentedFPS.Match;

namespace AugmentedFPS.EditorTools
{
    /// <summary>
    /// Creates/rebalances all 12 AugmentData ScriptableObject assets (7 rebalanced + 5 new)
    /// and constructs Map #3: "INDUSTRIAL COMPOUND" (56m x 86m multi-level 3-lane compound with
    /// 2-story Central Warehouse + Skybridge, West Sniper Corridor + Watchtower, East Shipping Container Yard,
    /// real 3D military props, lighting, and 24 tactical bot waypoints), wiring everything into SampleScene!
    /// </summary>
    public static class MapAndAugmentBuilder
    {
        private const string AugDir = "Assets/Data/Augments";

        [MenuItem("AugmentedFPS/Content/Build Large Map #3 (Industrial Compound) & 12 Balanced Augments")]
        public static void BuildLargeMapAndAugments()
        {
            Directory.CreateDirectory(AugDir);

            // 1. Update & create all 12 balanced AugmentData assets
            List<AugmentData> all12 = BuildAll12Augments();

            // 2. Build Arena_IndustrialCompound (56m x 86m) inside SampleScene & wire into RoundManager!
            var scene = EditorSceneManager.GetActiveScene();
            RoundManager rm = Object.FindObjectOfType<RoundManager>(true);
            if (rm == null)
            {
                Debug.LogError("[MapAndAugmentBuilder] RoundManager not found in active scene!");
                return;
            }

            rm.allAugments = all12;

            ArenaMapConfig compoundCfg = BuildIndustrialCompoundMap();

            if (rm.arenaMaps == null) rm.arenaMaps = new List<ArenaMapConfig>();
            // Replace existing Industrial Compound entry if re-running, else append as Map #3
            int existingIdx = rm.arenaMaps.FindIndex(m => m != null && m.mapName == "INDUSTRIAL COMPOUND");
            if (existingIdx >= 0) rm.arenaMaps[existingIdx] = compoundCfg;
            else rm.arenaMaps.Add(compoundCfg);

            // Keep only the active map enabled (default to our new large map so user sees it right away!)
            int newIdx = rm.arenaMaps.Count - 1;
            for (int i = 0; i < rm.arenaMaps.Count; i++)
            {
                if (rm.arenaMaps[i] != null && rm.arenaMaps[i].arenaRoot != null)
                    rm.arenaMaps[i].arenaRoot.SetActive(i == newIdx);
            }
            PlayerPrefs.SetInt("AFPS_SelectedMap", newIdx);

            EditorUtility.SetDirty(rm);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // Render crisp aerial overview screenshot of Industrial Compound for verification!
            string artifactDir = @"C:\Users\hss19\.gemini\antigravity\brain\afccedbd-9db4-4d6e-82fa-ed5548267299";
            if (Directory.Exists(artifactDir))
            {
                RenderMapPreview(compoundCfg.arenaRoot, Path.Combine(artifactDir, "preview_Map_IndustrialCompound.png"));
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            Debug.Log($"[MapAndAugmentBuilder] Built 12 balanced Augments & Large Map #3 '{compoundCfg.mapName}' (56m x 86m, {compoundCfg.tacticalWaypoints.Length} waypoints)!");
        }

        // =========================================================================
        // 1. 12 BALANCED AUGMENTS (7 Rebalanced + 5 Brand-New)
        // =========================================================================
        private static List<AugmentData> BuildAll12Augments()
        {
            List<AugmentData> list = new List<AugmentData>();

            // Delete legacy Explosive asset if it somehow still exists
            string legacyExp = $"{AugDir}/Aug_Explosive.asset";
            if (AssetDatabase.LoadAssetAtPath<AugmentData>(legacyExp) != null)
                AssetDatabase.DeleteAsset(legacyExp);

            // --- 7 Rebalanced Core Augments ---
            list.Add(SaveAugment("Aug_Ricochet", AugmentType.RicochetRounds,
                "도탄 탄환 (RICOCHET)", "RIC",
                "탄환이 벽과 바닥에 +2회 튕깁니다.\n벽에 튕길 때마다 피해량이 +25% 증폭됩니다.",
                new Color(1.00f, 0.70f, 0.00f)));

            list.Add(SaveAugment("Aug_Piercing", AugmentType.PiercingCore,
                "철갑 관통탄 (PIERCING)", "PRC",
                "두꺼운 엄폐물과 벽을 +1회 관통하며(최대 2.5m)\n기본 탄환 피해량이 +10% 증가합니다.",
                new Color(0.16f, 0.71f, 0.96f)));

            list.Add(SaveAugment("Aug_Multishot", AugmentType.Multishot,
                "확산 사격 (MULTISHOT)", "MLT",
                "단발 총기 탄환 +1발(발당 65% 피해, 전탄 명중 시 130%),\n샷건은 펠릿 +2발이 추가 발사됩니다.",
                new Color(1.00f, 0.88f, 0.40f)));

            list.Add(SaveAugment("Aug_SlideOvercharge", AugmentType.SlideOvercharge,
                "슬라이드 과충전 (SLIDE)", "SLD",
                "슬라이딩 시 즉시 완전 재장전되며 2.2초간 연사력 +22%!\n(재발동 대기시간 4초)",
                new Color(0.18f, 0.90f, 0.62f)));

            list.Add(SaveAugment("Aug_QuickdrawRapid", AugmentType.QuickdrawRapid,
                "퀵드로우 & 속사 (RAPID)", "QDR",
                "연사력 +14%, 정조준(ADS) 속도 +30%,\n재장전 시간 -15% 빨라집니다.",
                new Color(0.24f, 0.78f, 1.00f)));

            list.Add(SaveAugment("Aug_Vampiric", AugmentType.VampiricRounds,
                "흡혈 탄환 (VAMPIRIC)", "VMP",
                "적에게 입힌 피해의 18%만큼 즉시 체력을 회복합니다.\n(중첩 시 최대 50% 상한)",
                new Color(1.00f, 0.29f, 0.24f)));

            list.Add(SaveAugment("Aug_Lightweight", AugmentType.LightweightFrame,
                "경량화 프레임 (SPEED)", "LGT",
                "이동·질주·슬라이딩 속도 +13%, 점프 높이 +15% 증가!\n(이동속도 최대 +36% 상한)",
                new Color(0.20f, 0.92f, 0.66f)));

            // --- 5 Brand-New Tactical Augments ---
            list.Add(SaveAugment("Aug_Headhunter", AugmentType.Headhunter,
                "정밀 헤드헌터 (HEADHUNTER)", "HDH",
                "헤드샷 배율 +25%, 정조준 탄퍼짐 -35%, 반동 -15%.\n정밀 사격 교전에 특화된 증강입니다.",
                new Color(1.00f, 0.36f, 0.52f)));

            list.Add(SaveAugment("Aug_JuggernautPlate", AugmentType.JuggernautPlate,
                "방탄 플레이트 (ARMOR)", "ARM",
                "매 라운드 최대 체력 +40 증가 (200 → 240+ HP)!\n대신 이동 속도가 -5% 소폭 감소합니다.",
                new Color(0.38f, 0.62f, 0.96f)));

            list.Add(SaveAugment("Aug_ExtendedMag", AugmentType.ExtendedMag,
                "대용량 확장 탄창 (EXT MAG)", "MAG",
                "탄창 용량 +40%, 반동 -12%, 지향사격 탄퍼짐 -20%.\n지속 화력과 근접 난전 안정성이 크게 상승합니다.",
                new Color(0.98f, 0.58f, 0.16f)));

            list.Add(SaveAugment("Aug_HeavyCaliber", AugmentType.HeavyCaliber,
                "중구경 매그넘 (HEAVY)", "HVY",
                "탄환 피해량 +16%, 유효 사거리 +25% 증가!\n대신 연사력 -8%, 반동 +10% 증가합니다.",
                new Color(0.95f, 0.32f, 0.14f)));

            list.Add(SaveAugment("Aug_LongshotOptics", AugmentType.LongshotOptics,
                "장거리 탄도학 (LONGSHOT)", "LNG",
                "18m 이상 교전 시 거리에 비례해 최대 +28% 추가 피해!\n반동 -20%, 정조준 탄퍼짐 -25% 보정.",
                new Color(0.14f, 0.88f, 0.92f)));

            return list;
        }

        private static AugmentData SaveAugment(string fileName, AugmentType type, string displayName, string badge, string desc, Color col)
        {
            string path = $"{AugDir}/{fileName}.asset";
            AugmentData data = AssetDatabase.LoadAssetAtPath<AugmentData>(path);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<AugmentData>();
                AssetDatabase.CreateAsset(data, path);
            }
            data.augmentType = type;
            data.displayName = displayName;
            data.badgeCode = badge;
            data.description = desc;
            data.accentColor = col;
            EditorUtility.SetDirty(data);
            return data;
        }

        // =========================================================================
        // 2. LARGE MAP #3: INDUSTRIAL COMPOUND (56m x 86m · Multi-Level 3-Lane)
        // =========================================================================
        private static ArenaMapConfig BuildIndustrialCompoundMap()
        {
            GameObject old = GameObject.Find("Arena_IndustrialCompound");
            if (old != null) Object.DestroyImmediate(old);

            GameObject root = new GameObject("Arena_IndustrialCompound");
            Transform tRoot = root.transform;

            // Load existing realistic PBR arena materials + create 3 industrial shipping container accents
            Material matFloor    = LoadMat("Assets/Materials/Mat_Floor.mat", new Color(0.24f, 0.25f, 0.27f));
            Material matLane     = LoadMat("Assets/Materials/Mat_FloorLane.mat", new Color(0.29f, 0.30f, 0.32f));
            Material matWall     = LoadMat("Assets/Materials/Mat_Wall.mat", new Color(0.32f, 0.34f, 0.37f));
            Material matCover    = LoadMat("Assets/Materials/Mat_CoverPrimary.mat", new Color(0.26f, 0.28f, 0.31f));
            Material matTrim     = LoadMat("Assets/Materials/Mat_CoverTrim.mat", new Color(0.18f, 0.20f, 0.23f));
            Material matRicochet = LoadMat("Assets/Materials/Mat_RicochetPlate.mat", new Color(0.86f, 0.62f, 0.14f));
            Material matZoneA    = LoadMat("Assets/Materials/Mat_PlayerZone.mat", new Color(0.16f, 0.56f, 0.85f));
            Material matZoneB    = LoadMat("Assets/Materials/Mat_EnemyZone.mat", new Color(0.82f, 0.26f, 0.22f));

            Material matContBlue  = EnsureColorMat("Assets/Materials/Mat_ContainerBlue.mat",  new Color(0.16f, 0.28f, 0.40f), 0.35f, 0.32f);
            Material matContRust  = EnsureColorMat("Assets/Materials/Mat_ContainerRust.mat",  new Color(0.46f, 0.20f, 0.15f), 0.35f, 0.30f);
            Material matContOlive = EnsureColorMat("Assets/Materials/Mat_ContainerOlive.mat", new Color(0.24f, 0.30f, 0.20f), 0.30f, 0.28f);
            Material matSiloSteel = EnsureColorMat("Assets/Materials/Mat_SiloSteel.mat",      new Color(0.48f, 0.51f, 0.55f), 0.72f, 0.52f);
            Material matCatwalk   = EnsureColorMat("Assets/Materials/Mat_SteelCatwalk.mat",   new Color(0.22f, 0.25f, 0.29f), 0.65f, 0.45f);

            // Real 3D prop prefabs already imported in project
            GameObject pBarrier = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Models/concrete_road_barrier/concrete_road_barrier.fbx");
            Material mBarrier   = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Mat_Prop_concrete_road_barrier.mat");
            GameObject pCrate   = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Models/old_military_crate/old_military_crate.fbx");
            Material mCrate     = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Mat_Prop_old_military_crate.mat");
            GameObject pBarrel1 = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Models/Barrel_01/Barrel_01.fbx");
            Material mBarrel1   = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Mat_Prop_Barrel_01.mat");
            GameObject pBarrel3 = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Models/barrel_03/barrel_03.fbx");
            Material mBarrel3   = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Mat_Prop_barrel_03.mat");
            GameObject pLight   = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Models/caged_hanging_light/caged_hanging_light.fbx");
            Material mLight     = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Mat_Prop_caged_hanging_light.mat");

            const float W = 56f; // X: -28 .. +28
            const float L = 86f; // Z: -43 .. +43
            const float WallH = 10.5f;

            // ---- 1. BASE GROUND & ROAD LANES (56m x 86m) ----
            AddBlock(tRoot, "Floor_Compound", new Vector3(0f, -0.5f, 0f), new Vector3(W + 2f, 1.0f, L + 2f), matFloor);
            AddBlock(tRoot, "Road_Mid",  new Vector3(  0f, 0.01f, 0f), new Vector3(11.0f, 0.02f, L - 4f), matLane, false);
            AddBlock(tRoot, "Road_West", new Vector3(-20f, 0.01f, 0f), new Vector3( 7.5f, 0.02f, L - 8f), matLane, false);
            AddBlock(tRoot, "Road_East", new Vector3( 20f, 0.01f, 0f), new Vector3( 7.5f, 0.02f, L - 8f), matLane, false);
            AddBlock(tRoot, "SpawnPad_South", new Vector3(0f, 0.02f, -38f), new Vector3(14f, 0.04f, 6f), matZoneA, false);
            AddBlock(tRoot, "SpawnPad_North", new Vector3(0f, 0.02f,  38f), new Vector3(14f, 0.04f, 6f), matZoneB, false);

            // ---- 2. PERIMETER COMPOUND WALLS & STRUCTURAL PILLARS ----
            AddBlock(tRoot, "Wall_North", new Vector3(0f, WallH * 0.5f,  L * 0.5f), new Vector3(W + 1f, WallH, 1.2f), matWall);
            AddBlock(tRoot, "Wall_South", new Vector3(0f, WallH * 0.5f, -L * 0.5f), new Vector3(W + 1f, WallH, 1.2f), matWall);
            AddBlock(tRoot, "Wall_West",  new Vector3(-W * 0.5f, WallH * 0.5f, 0f), new Vector3(1.2f, WallH, L + 1f), matWall);
            AddBlock(tRoot, "Wall_East",  new Vector3( W * 0.5f, WallH * 0.5f, 0f), new Vector3(1.2f, WallH, L + 1f), matWall);

            for (int z = -36; z <= 36; z += 12)
            {
                AddBlock(tRoot, $"PerimeterPillar_W_{z}", new Vector3(-W * 0.5f + 0.8f, WallH * 0.5f, z), new Vector3(1.1f, WallH, 1.1f), matTrim);
                AddBlock(tRoot, $"PerimeterPillar_E_{z}", new Vector3( W * 0.5f - 0.8f, WallH * 0.5f, z), new Vector3(1.1f, WallH, 1.1f), matTrim);
            }

            // ---- 3. SPAWN PROTECTION COVER (South Z=-38 & North Z=+38) ----
            foreach (int sign in new[] { -1, 1 })
            {
                string tag = sign < 0 ? "South" : "North";
                // Spawn sightline blocker bunker directly ahead of spawn (prevents instant spawn sniping!)
                AddBlock(tRoot, $"SpawnBunker_{tag}", new Vector3(0f, 1.65f, sign * 30.5f), new Vector3(9.5f, 3.3f, 1.4f), matCover);
                AddBlock(tRoot, $"SpawnBunkerTrim_{tag}", new Vector3(0f, 3.4f, sign * 30.5f), new Vector3(9.8f, 0.25f, 1.6f), matTrim);
                // Side exit barriers into West & East lanes
                AddBlock(tRoot, $"SpawnFlankW_{tag}", new Vector3(-13.5f, 1.25f, sign * 33.5f), new Vector3(5.0f, 2.5f, 1.2f), matCover);
                AddBlock(tRoot, $"SpawnFlankE_{tag}", new Vector3( 13.5f, 1.25f, sign * 33.5f), new Vector3(5.0f, 2.5f, 1.2f), matCover);
                // Concrete barriers & military crates around spawn bays
                PlaceProp(tRoot, pBarrier, mBarrier, $"Barrier_{tag}_1", new Vector3(-7.0f, 0f, sign * 34.5f), new Vector3(0f, 18f * sign, 0f), 1.35f);
                PlaceProp(tRoot, pBarrier, mBarrier, $"Barrier_{tag}_2", new Vector3( 7.0f, 0f, sign * 34.5f), new Vector3(0f, -18f * sign, 0f), 1.35f);
                PlaceProp(tRoot, pCrate, mCrate, $"Crate_{tag}_W", new Vector3(-16.5f, 0f, sign * 37.0f), new Vector3(0f, 25f, 0f), 1.45f);
                PlaceProp(tRoot, pBarrel1, mBarrel1, $"Barrel_{tag}_E", new Vector3(16.5f, 0f, sign * 37.5f), Vector3.zero, 1.30f);
            }

            // ---- 4. CENTER LANE — 2-STORY LOGISTICS WAREHOUSE & ELEVATED SKYBRIDGE (X: -11..+11, Z: -16..+16) ----
            const float DeckY = 3.80f;

            // Warehouse outer side walls with wide open central doorway arches (Z: -5..+5 open!)
            foreach (int sx in new[] { -1, 1 })
            {
                string side = sx < 0 ? "W" : "E";
                AddBlock(tRoot, $"WarehouseWall_{side}S", new Vector3(sx * 11.2f, 4.0f, -11.5f), new Vector3(0.9f, 8.0f, 10.5f), matWall);
                AddBlock(tRoot, $"WarehouseWall_{side}N", new Vector3(sx * 11.2f, 4.0f,  11.5f), new Vector3(0.9f, 8.0f, 10.5f), matWall);
                AddBlock(tRoot, $"WarehouseHeader_{side}", new Vector3(sx * 11.2f, 6.8f, 0f),    new Vector3(0.9f, 2.4f, 12.6f), matTrim);
            }
            // Overhead warehouse roof beams (open sky skylights between beams for crisp lighting!)
            for (int bz = -14; bz <= 14; bz += 7)
                AddBlock(tRoot, $"RoofTruss_{bz}", new Vector3(0f, 8.2f, bz), new Vector3(23.2f, 0.7f, 0.8f), matTrim);

            // Ground-floor tactical cover inside warehouse + angled Ricochet Steel Deflector Plates!
            AddBlock(tRoot, "MidPillar_SW", new Vector3(-5.5f, 1.9f, -7.0f), new Vector3(1.2f, 3.8f, 1.2f), matTrim);
            AddBlock(tRoot, "MidPillar_SE", new Vector3( 5.5f, 1.9f, -7.0f), new Vector3(1.2f, 3.8f, 1.2f), matTrim);
            AddBlock(tRoot, "MidPillar_NW", new Vector3(-5.5f, 1.9f,  7.0f), new Vector3(1.2f, 3.8f, 1.2f), matTrim);
            AddBlock(tRoot, "MidPillar_NE", new Vector3( 5.5f, 1.9f,  7.0f), new Vector3(1.2f, 3.8f, 1.2f), matTrim);

            // Center chest-high loading island + dual 45-deg Ricochet steel bank-shot plates!
            AddBlock(tRoot, "MidCenterCover", new Vector3(0f, 0.85f, 0f), new Vector3(4.6f, 1.7f, 2.2f), matCover);
            AddBlock(tRoot, "RicochetPlate_W", new Vector3(-6.2f, 1.4f, 0f), new Vector3(3.4f, 2.8f, 0.35f), matRicochet, true, Quaternion.Euler(0f, 45f, 0f));
            AddBlock(tRoot, "RicochetPlate_E", new Vector3( 6.2f, 1.4f, 0f), new Vector3(3.4f, 2.8f, 0.35f), matRicochet, true, Quaternion.Euler(0f, -45f, 0f));
            PlaceProp(tRoot, pCrate, mCrate, "MidCrate_S", new Vector3(-2.8f, 0f, -9.5f), new Vector3(0f, 12f, 0f), 1.4f);
            PlaceProp(tRoot, pCrate, mCrate, "MidCrate_N", new Vector3( 2.8f, 0f,  9.5f), new Vector3(0f, -15f, 0f), 1.4f);
            PlaceProp(tRoot, pBarrel3, mBarrel3, "MidBarrel_1", new Vector3( 3.2f, 0f, -3.5f), Vector3.zero, 1.35f);
            PlaceProp(tRoot, pBarrel1, mBarrel1, "MidBarrel_2", new Vector3(-3.2f, 0f,  3.5f), Vector3.zero, 1.35f);

            // 2nd Floor Steel Catwalk Decks (North & South mezzanines + Central Skybridge + Flanking Balcony Spurs!)
            AddBlock(tRoot, "Deck2F_South",   new Vector3(0f, DeckY - 0.2f, -12.5f), new Vector3(21.6f, 0.4f, 6.0f), matCatwalk);
            AddBlock(tRoot, "Deck2F_North",   new Vector3(0f, DeckY - 0.2f,  12.5f), new Vector3(21.6f, 0.4f, 6.0f), matCatwalk);
            AddBlock(tRoot, "Deck2F_BridgeW", new Vector3(-8.2f, DeckY - 0.2f, 0f),  new Vector3( 4.6f, 0.4f, 19.2f), matCatwalk);
            AddBlock(tRoot, "Deck2F_BridgeE", new Vector3( 8.2f, DeckY - 0.2f, 0f),  new Vector3( 4.6f, 0.4f, 19.2f), matCatwalk);
            AddBlock(tRoot, "Deck2F_CenterCross", new Vector3(0f, DeckY - 0.2f, 0f), new Vector3(12.2f, 0.4f, 4.4f), matCatwalk);

            // 2nd Floor Waist-High Tactical Cover Parapets (crouch hides fully, standing peeks cleanly!)
            AddBlock(tRoot, "Rail2F_S_Mid", new Vector3(0f, DeckY + 0.55f, -15.3f), new Vector3(11.0f, 1.1f, 0.35f), matTrim);
            AddBlock(tRoot, "Rail2F_N_Mid", new Vector3(0f, DeckY + 0.55f,  15.3f), new Vector3(11.0f, 1.1f, 0.35f), matTrim);
            AddBlock(tRoot, "Rail2F_CenterS", new Vector3(0f, DeckY + 0.55f, -2.0f), new Vector3(5.6f, 1.1f, 0.30f), matCover);
            AddBlock(tRoot, "Rail2F_CenterN", new Vector3(0f, DeckY + 0.55f,  2.0f), new Vector3(5.6f, 1.1f, 0.30f), matCover);
            AddBlock(tRoot, "Cover2F_BridgeW", new Vector3(-6.2f, DeckY + 0.65f, 0f), new Vector3(0.4f, 1.3f, 4.2f), matCover);
            AddBlock(tRoot, "Cover2F_BridgeE", new Vector3( 6.2f, DeckY + 0.65f, 0f), new Vector3(0.4f, 1.3f, 4.2f), matCover);

            // 4 Smooth Wide Access Ramps up to Warehouse 2nd Floor (21 deg slope, buttery smooth climb!)
            AddRamp(tRoot, "Ramp_Mid_SW", new Vector3(-8.4f, 0f, -25.2f), new Vector3(-8.4f, DeckY, -15.3f), 3.4f, matCatwalk);
            AddRamp(tRoot, "Ramp_Mid_SE", new Vector3( 8.4f, 0f, -25.2f), new Vector3( 8.4f, DeckY, -15.3f), 3.4f, matCatwalk);
            AddRamp(tRoot, "Ramp_Mid_NW", new Vector3(-8.4f, 0f,  25.2f), new Vector3(-8.4f, DeckY,  15.3f), 3.4f, matCatwalk);
            AddRamp(tRoot, "Ramp_Mid_NE", new Vector3( 8.4f, 0f,  25.2f), new Vector3( 8.4f, DeckY,  15.3f), 3.4f, matCatwalk);

            // ---- 5. WEST LANE (X: -28..-12) — 76m LONG SNIPER CORRIDOR + WEST WATCHTOWER (Y = 3.6m) ----
            const float TowerY = 3.60f;
            AddBlock(tRoot, "WestWatchtower_Deck", new Vector3(-22.2f, TowerY - 0.2f, 0f), new Vector3(6.8f, 0.4f, 8.8f), matCatwalk);
            AddBlock(tRoot, "WestWatchtower_Pillar1", new Vector3(-25.0f, TowerY * 0.5f, -3.8f), new Vector3(0.7f, TowerY, 0.7f), matTrim);
            AddBlock(tRoot, "WestWatchtower_Pillar2", new Vector3(-25.0f, TowerY * 0.5f,  3.8f), new Vector3(0.7f, TowerY, 0.7f), matTrim);
            AddBlock(tRoot, "WestWatchtower_Pillar3", new Vector3(-19.4f, TowerY * 0.5f, -3.8f), new Vector3(0.7f, TowerY, 0.7f), matTrim);
            AddBlock(tRoot, "WestWatchtower_Pillar4", new Vector3(-19.4f, TowerY * 0.5f,  3.8f), new Vector3(0.7f, TowerY, 0.7f), matTrim);
            // Sniper Parapet on East & N/S faces of Watchtower
            AddBlock(tRoot, "WestTower_RailE", new Vector3(-18.95f, TowerY + 0.55f, 0f), new Vector3(0.35f, 1.1f, 5.2f), matCover);
            AddBlock(tRoot, "WestTower_RailS", new Vector3(-22.8f,  TowerY + 0.55f, -4.2f), new Vector3(3.0f, 1.1f, 0.35f), matCover);
            AddBlock(tRoot, "WestTower_RailN", new Vector3(-22.8f,  TowerY + 0.55f,  4.2f), new Vector3(3.0f, 1.1f, 0.35f), matCover);
            // Twin smooth ramps up to West Watchtower
            AddRamp(tRoot, "Ramp_WestTower_S", new Vector3(-21.0f, 0f, -13.5f), new Vector3(-21.0f, TowerY, -4.2f), 2.8f, matCatwalk);
            AddRamp(tRoot, "Ramp_WestTower_N", new Vector3(-21.0f, 0f,  13.5f), new Vector3(-21.0f, TowerY,  4.2f), 2.8f, matCatwalk);

            // Industrial Cylindrical Fuel Silos & Concrete Sniper Cover along West Corridor
            AddCylinderCover(tRoot, "FuelSilo_SW1", new Vector3(-24.2f, 2.8f, -23.5f), 2.1f, 5.6f, matSiloSteel);
            AddCylinderCover(tRoot, "FuelSilo_SW2", new Vector3(-24.2f, 2.8f, -18.5f), 2.1f, 5.6f, matSiloSteel);
            AddCylinderCover(tRoot, "FuelSilo_NW1", new Vector3(-24.2f, 2.8f,  23.5f), 2.1f, 5.6f, matSiloSteel);
            AddCylinderCover(tRoot, "FuelSilo_NW2", new Vector3(-24.2f, 2.8f,  18.5f), 2.1f, 5.6f, matSiloSteel);

            AddBlock(tRoot, "WestCover_MidS", new Vector3(-15.5f, 1.0f, -20.0f), new Vector3(3.6f, 2.0f, 1.1f), matCover);
            AddBlock(tRoot, "WestCover_MidN", new Vector3(-15.5f, 1.0f,  20.0f), new Vector3(3.6f, 2.0f, 1.1f), matCover);
            PlaceProp(tRoot, pBarrier, mBarrier, "WestBarrier_S", new Vector3(-18.5f, 0f, -27.0f), new Vector3(0f, 12f, 0f), 1.4f);
            PlaceProp(tRoot, pBarrier, mBarrier, "WestBarrier_N", new Vector3(-18.5f, 0f,  27.0f), new Vector3(0f, -12f, 0f), 1.4f);

            // ---- 6. EAST LANE (X: +12..+28) — SHIPPING CONTAINER YARD & ELEVATED CRANE DECK ----
            // Staggered Shipping Containers creating rich CQB & Ricochet corridors!
            AddShippingContainer(tRoot, "Container_SE1", new Vector3(18.5f, 0f, -24.5f),  14f, matContBlue,  matTrim);
            AddShippingContainer(tRoot, "Container_SE2", new Vector3(24.0f, 0f, -14.5f),   0f, matContRust,  matTrim);
            AddShippingContainer(tRoot, "Container_MidE",new Vector3(17.5f, 0f,  -5.5f), -18f, matContOlive, matTrim);
            AddShippingContainer(tRoot, "Container_MidE2",new Vector3(17.5f, 0f,   5.5f),  18f, matContBlue,  matTrim);
            AddShippingContainer(tRoot, "Container_NE2", new Vector3(24.0f, 0f,  14.5f),   0f, matContOlive, matTrim);
            AddShippingContainer(tRoot, "Container_NE1", new Vector3(18.5f, 0f,  24.5f), -14f, matContRust,  matTrim);

            // Stacked 2nd-tier sniper-blocking container + Climbable East Overlook Platform (Y = 3.0m)
            const float EastDeckY = 3.00f;
            AddBlock(tRoot, "EastOverlook_Deck", new Vector3(23.5f, EastDeckY - 0.2f, 0f), new Vector3(6.0f, 0.4f, 8.6f), matCatwalk);
            AddBlock(tRoot, "EastOverlook_RailW", new Vector3(20.65f, EastDeckY + 0.55f, 0f), new Vector3(0.35f, 1.1f, 5.0f), matCover);
            AddBlock(tRoot, "EastOverlook_Pillar1", new Vector3(20.8f, EastDeckY * 0.5f, -3.8f), new Vector3(0.6f, EastDeckY, 0.6f), matTrim);
            AddBlock(tRoot, "EastOverlook_Pillar2", new Vector3(20.8f, EastDeckY * 0.5f,  3.8f), new Vector3(0.6f, EastDeckY, 0.6f), matTrim);
            AddRamp(tRoot, "Ramp_EastDeck_S", new Vector3(23.5f, 0f, -11.5f), new Vector3(23.5f, EastDeckY, -4.1f), 2.6f, matCatwalk);
            AddRamp(tRoot, "Ramp_EastDeck_N", new Vector3(23.5f, 0f,  11.5f), new Vector3(23.5f, EastDeckY,  4.1f), 2.6f, matCatwalk);

            // Extra angled Ricochet Plate in East Container Yard!
            AddBlock(tRoot, "RicochetPlate_EastYard", new Vector3(14.5f, 1.4f, 0f), new Vector3(3.2f, 2.8f, 0.35f), matRicochet, true, Quaternion.Euler(0f, 90f, 0f));
            PlaceProp(tRoot, pBarrel1, mBarrel1, "EastBarrel_S", new Vector3(14.2f, 0f, -17.0f), Vector3.zero, 1.35f);
            PlaceProp(tRoot, pBarrel3, mBarrel3, "EastBarrel_N", new Vector3(14.2f, 0f,  17.0f), Vector3.zero, 1.35f);

            // ---- 7. INDUSTRIAL OVERHEAD LIGHTING (Balanced Atmosphere + High Readability) ----
            AddAreaLight(tRoot, "Light_MidCenter",   new Vector3(  0f, 7.2f,   0f), new Color(1.00f, 0.94f, 0.84f), 1.6f, 28f);
            AddAreaLight(tRoot, "Light_SouthDock",   new Vector3(  0f, 6.8f, -30f), new Color(0.84f, 0.92f, 1.00f), 1.4f, 26f);
            AddAreaLight(tRoot, "Light_NorthDepot",  new Vector3(  0f, 6.8f,  30f), new Color(1.00f, 0.88f, 0.80f), 1.4f, 26f);
            AddAreaLight(tRoot, "Light_WestTower",   new Vector3(-21f, 7.5f,   0f), new Color(0.88f, 0.94f, 1.00f), 1.3f, 26f);
            AddAreaLight(tRoot, "Light_EastYard",    new Vector3( 21f, 7.2f,   0f), new Color(1.00f, 0.90f, 0.78f), 1.3f, 26f);
            PlaceProp(tRoot, pLight, mLight, "HangingLight_MidS", new Vector3(0f, 7.4f, -7f), Vector3.zero, 1.4f);
            PlaceProp(tRoot, pLight, mLight, "HangingLight_MidN", new Vector3(0f, 7.4f,  7f), Vector3.zero, 1.4f);

            // ---- 8. SPAWN POINTS & 24 TACTICAL BOT WAYPOINTS (Ground + Ramps + 2F + Watchtower + Container Yard) ----
            Transform spawnA = MakeEmpty(tRoot, "SpawnA_Compound", new Vector3(0f, 0.1f, -38.0f), Quaternion.Euler(0f,   0f, 0f));
            Transform spawnB = MakeEmpty(tRoot, "SpawnB_Compound", new Vector3(0f, 0.1f,  38.0f), Quaternion.Euler(0f, 180f, 0f));

            Vector3[] wpCoords =
            {
                // South & North Lane Connectors
                new Vector3(-16f, 0.2f, -32f), new Vector3(  0f, 0.2f, -26f), new Vector3( 16f, 0.2f, -32f),
                new Vector3(-16f, 0.2f,  32f), new Vector3(  0f, 0.2f,  26f), new Vector3( 16f, 0.2f,  32f),
                // Mid Warehouse Ground Floor
                new Vector3(-4f, 0.2f, -13f), new Vector3( 4f, 0.2f, -13f),
                new Vector3(-4f, 0.2f,   0f), new Vector3( 4f, 0.2f,   0f),
                new Vector3(-4f, 0.2f,  13f), new Vector3( 4f, 0.2f,  13f),
                // Mid Warehouse 2nd Floor Catwalk & Skybridge
                new Vector3(-8.4f, DeckY + 0.2f, -12.5f), new Vector3( 8.4f, DeckY + 0.2f, -12.5f),
                new Vector3( 0.0f, DeckY + 0.2f,   0.0f),
                new Vector3(-8.4f, DeckY + 0.2f,  12.5f), new Vector3( 8.4f, DeckY + 0.2f,  12.5f),
                // West Sniper Lane & Watchtower
                new Vector3(-19f, 0.2f, -22f), new Vector3(-21f, TowerY + 0.2f, 0f), new Vector3(-19f, 0.2f, 22f),
                // East Shipping Container Yard & Overlook
                new Vector3( 16f, 0.2f, -18f), new Vector3( 23.5f, EastDeckY + 0.2f, 0f), new Vector3( 16f, 0.2f, 18f),
                new Vector3( 14f, 0.2f,   0f)
            };

            Transform wpRoot = MakeEmpty(tRoot, "Waypoints_Compound", Vector3.zero, Quaternion.identity);
            Transform[] wps = new Transform[wpCoords.Length];
            for (int i = 0; i < wpCoords.Length; i++)
                wps[i] = MakeEmpty(wpRoot, $"WP_Compound_{i:00}", wpCoords[i], Quaternion.identity);

            return new ArenaMapConfig
            {
                mapName = "INDUSTRIAL COMPOUND",
                mapSubtitle = "대형 복합기지 · 2층 창고 & 저격 타워",
                arenaRoot = root,
                spawnPointA = spawnA,
                spawnPointB = spawnB,
                tacticalWaypoints = wps,
                titleOrbitCenter = new Vector3(0f, 3.8f, 0f),
                titleOrbitRadius = 25.5f,
                titleOrbitHeight = 13.5f
            };
        }

        // =========================================================================
        // ARCHITECTURE HELPERS
        // =========================================================================
        private static void AddBlock(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, bool withCollider = true, Quaternion? rot = null)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;
            if (!withCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private static void AddCylinderCover(Transform parent, string name, Vector3 pos, float radius, float height, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private static void AddShippingContainer(Transform parent, string name, Vector3 groundPos, float yawDeg, Material bodyMat, Material trimMat)
        {
            GameObject g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = groundPos;
            g.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
            AddBlock(g.transform, "Body", new Vector3(0f, 1.45f, 0f), new Vector3(2.6f, 2.9f, 6.4f), bodyMat);
            AddBlock(g.transform, "TopFrame", new Vector3(0f, 2.95f, 0f), new Vector3(2.72f, 0.14f, 6.52f), trimMat, false);
            AddBlock(g.transform, "BotFrame", new Vector3(0f, 0.07f, 0f), new Vector3(2.72f, 0.14f, 6.52f), trimMat, false);
        }

        private static void AddRamp(Transform parent, string name, Vector3 bottomCenter, Vector3 topCenter, float width, Material mat)
        {
            Vector3 delta = topCenter - bottomCenter;
            float len = delta.magnitude;
            Vector3 mid = (bottomCenter + topCenter) * 0.5f;
            Quaternion rot = Quaternion.LookRotation(delta.normalized, Vector3.up);
            // Offset slab downward by half-thickness along its local -Y so the top surface meets bottomCenter & topCenter flush!
            const float thick = 0.36f;
            Vector3 center = mid - (rot * Vector3.up) * (thick * 0.5f);
            AddBlock(parent, name, center, new Vector3(width, thick, len + 0.35f), mat, true, rot);
        }

        private static void PlaceProp(Transform parent, GameObject prefab, Material matOverride, string name, Vector3 pos, Vector3 euler, float scale)
        {
            if (prefab == null) return;
            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            inst.name = name;
            inst.transform.localPosition = pos;
            inst.transform.localRotation = Quaternion.Euler(euler);
            inst.transform.localScale = Vector3.one * scale;
            if (matOverride != null)
            {
                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
                    r.sharedMaterial = matOverride;
            }
            if (inst.GetComponentInChildren<Collider>() == null)
            {
                Renderer r = inst.GetComponentInChildren<Renderer>();
                if (r != null)
                {
                    BoxCollider bc = inst.AddComponent<BoxCollider>();
                    bc.center = inst.transform.InverseTransformPoint(r.bounds.center);
                    Vector3 sz = r.bounds.size / Mathf.Max(0.01f, scale);
                    bc.size = sz;
                }
            }
        }

        private static void AddAreaLight(Transform parent, string name, Vector3 pos, Color col, float intensity, float range)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = col;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
        }

        private static Transform MakeEmpty(Transform parent, string name, Vector3 pos, Quaternion rot)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            return go.transform;
        }

        private static Material LoadMat(string path, Color fallback)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            return EnsureColorMat(path, fallback, 0.25f, 0.30f);
        }

        private static Material EnsureColorMat(string path, Color col, float metal, float smooth)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find("Standard");
            m.SetColor("_Color", col);
            m.SetFloat("_Metallic", metal);
            m.SetFloat("_Glossiness", smooth);
            EditorUtility.SetDirty(m);
            return m;
        }

        private static void RenderMapPreview(GameObject mapRoot, string outPngPath)
        {
            if (mapRoot == null) return;
            GameObject camGo = new GameObject("__TempMapPreviewCam__");
            Camera cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 48f;
            cam.nearClipPlane = 0.2f;
            cam.farClipPlane = 240f;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            cam.transform.position = new Vector3(26f, 24f, -38f);
            cam.transform.LookAt(new Vector3(0f, 2.5f, 4f), Vector3.up);

            RenderTexture rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
            RenderTexture prev = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;

            Texture2D tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
            tex.Apply();
            File.WriteAllBytes(outPngPath, tex.EncodeToPNG());

            cam.targetTexture = null;
            RenderTexture.active = prev;
            rt.Release();
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(camGo);
        }
    }
}
