using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using AugmentedFPS.AI;
using AugmentedFPS.Combat;
using AugmentedFPS.Networking;

namespace AugmentedFPS.EditorTools
{
    /// <summary>
    /// High-smoothness sculpted 3D Special Forces Tactical Operator generator.
    /// Eliminates polygonal/faceted edges using high-segment anatomical lofts (36 radial segments),
    /// true subdivided pillow/rounded-box surfaces (multi-segment rounded corners & organic bulge),
    /// area-weighted smooth crease-angle vertex normal welding, cloth-fold normal maps, and HDRI studio lighting.
    /// </summary>
    public static class TacticalCharacterGenerator
    {
        private const string CharRoot = "Assets/Art/Character";
        private const string MeshRoot = "Assets/Art/Character/Meshes";
        private const string TexRoot  = "Assets/Art/Character/Textures";
        private const string MatRoot  = "Assets/Art/Character/Materials";
        private const string OperatorPrefabPath = "Assets/Art/Character/TacticalOperator.prefab";

        private class CharPalette
        {
            public Material UniformRipstop;
            public Material VestCordura;
            public Material HelmetMatte;
            public Material ArmorPolymer;
            public Material LeatherDark;
            public Material VisorAmber;
            public Material NvgLens;
            public Material MetalHardware;
            public Material BalaclavaDark;
            public Material DarkRecess;
        }

        private struct LoftSec
        {
            public Vector3 Center;
            public float Rx;
            public float Rz;
            public float Power;
            public LoftSec(Vector3 c, float rx, float rz, float pow = 2.0f)
            {
                Center = c; Rx = rx; Rz = rz; Power = pow;
            }
        }

        // =========================================================================
        // HIGH-SMOOTHNESS SUBDIVIDED / SUPERQUADRIC MESH BUILDER (Zero Facets!)
        // =========================================================================
        private class SmoothPartBuilder
        {
            private readonly List<Vector3> verts = new List<Vector3>(8192);
            private readonly List<Vector2> uvs   = new List<Vector2>(8192);
            private readonly List<Material> mats = new List<Material>();
            private readonly List<List<int>> tris = new List<List<int>>();

            private int Sub(Material m)
            {
                for (int i = 0; i < mats.Count; i++) if (mats[i] == m) return i;
                mats.Add(m);
                tris.Add(new List<int>(2048));
                return mats.Count - 1;
            }

            private void AddTriRaw(int s, Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc)
            {
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                uvs.Add(ua); uvs.Add(ub); uvs.Add(uc);
                tris[s].Add(i); tris[s].Add(i + 1); tris[s].Add(i + 2);
            }

            /// <summary>
            /// True smooth rounded superellipsoid / pillow-box (zero sharp polygon edges!).
            /// Ideal for ballistic plates, stuffed Cordura pouches, assault packs, knee pads, goggles, boots, and holsters!
            /// </summary>
            public void AddSmoothPillowBox(Material mat, Vector3 center, Vector3 size, float roundness = 0.35f, Quaternion? rotOpt = null, int segU = 28, int segV = 16)
            {
                int s = Sub(mat);
                Quaternion rot = rotOpt ?? Quaternion.identity;
                Vector3 half = size * 0.5f;
                // Superellipsoid exponents: 1.0 = pure ellipsoid, 0.25 = softly rounded tactical box
                float e = Mathf.Lerp(0.18f, 0.92f, Mathf.Clamp01(roundness));

                Vector3[,] grid = new Vector3[segV + 1, segU + 1];
                Vector2[,] uvGrid = new Vector2[segV + 1, segU + 1];

                for (int iv = 0; iv <= segV; iv++)
                {
                    float vFrac = iv / (float)segV;
                    float phi = (vFrac - 0.5f) * Mathf.PI; // -pi/2 .. +pi/2
                    float sp = Mathf.Sin(phi), cp = Mathf.Cos(phi);
                    float yS = SignedPow(sp, e);
                    float rXY = SignedPow(cp, e);

                    for (int iu = 0; iu <= segU; iu++)
                    {
                        float uFrac = iu / (float)segU;
                        float theta = uFrac * Mathf.PI * 2f;
                        float xS = rXY * SignedPow(Mathf.Cos(theta), e);
                        float zS = rXY * SignedPow(Mathf.Sin(theta), e);

                        Vector3 local = new Vector3(xS * half.x, yS * half.y, zS * half.z);
                        grid[iv, iu] = center + rot * local;
                        uvGrid[iv, iu] = new Vector2(uFrac * 2.5f, vFrac * 2.0f);
                    }
                }

                for (int iv = 0; iv < segV; iv++)
                {
                    for (int iu = 0; iu < segU; iu++)
                    {
                        Vector3 p00 = grid[iv, iu], p01 = grid[iv, iu + 1];
                        Vector3 p10 = grid[iv + 1, iu], p11 = grid[iv + 1, iu + 1];
                        Vector2 u00 = uvGrid[iv, iu], u01 = uvGrid[iv, iu + 1];
                        Vector2 u10 = uvGrid[iv + 1, iu], u11 = uvGrid[iv + 1, iu + 1];

                        if (iv > 0) AddTriRaw(s, p00, p11, p01, u00, u11, u01);
                        if (iv < segV - 1) AddTriRaw(s, p00, p10, p11, u00, u10, u11);
                    }
                }
            }

            /// <summary>
            /// High-resolution Catmull-Rom spline-interpolated organic loft (36 radial segments, automatic vertical subdivision!).
            /// Eliminates every horizontal ring seam on torso, limbs, helmet dome, balaclava, and combat boots!
            /// </summary>
            public void AddSmoothLoft(Material mat, LoftSec[] ctrl, int radialSegs = 36, int subStepsPerSpan = 3, bool capStart = true, bool capEnd = true)
            {
                int s = Sub(mat);
                if (ctrl.Length < 2) return;

                // Subdivide control rings smoothly via Catmull-Rom spline!
                List<LoftSec> secs = new List<LoftSec>();
                for (int i = 0; i < ctrl.Length - 1; i++)
                {
                    LoftSec p0 = ctrl[Mathf.Max(0, i - 1)];
                    LoftSec p1 = ctrl[i];
                    LoftSec p2 = ctrl[i + 1];
                    LoftSec p3 = ctrl[Mathf.Min(ctrl.Length - 1, i + 2)];

                    int steps = Mathf.Max(1, subStepsPerSpan);
                    for (int st = 0; st < steps; st++)
                    {
                        float t = st / (float)steps;
                        secs.Add(new LoftSec(
                            CatmullRom(p0.Center, p1.Center, p2.Center, p3.Center, t),
                            Mathf.Max(0.002f, CatmullRom(p0.Rx, p1.Rx, p2.Rx, p3.Rx, t)),
                            Mathf.Max(0.002f, CatmullRom(p0.Rz, p1.Rz, p2.Rz, p3.Rz, t)),
                            Mathf.Lerp(p1.Power, p2.Power, t)));
                    }
                }
                secs.Add(ctrl[ctrl.Length - 1]);

                int rings = secs.Count;
                Vector3[,] pos = new Vector3[rings, radialSegs];
                for (int r = 0; r < rings; r++)
                {
                    LoftSec sc = secs[r];
                    float exp = 2f / Mathf.Max(1.2f, sc.Power);
                    for (int k = 0; k < radialSegs; k++)
                    {
                        float a = (k / (float)radialSegs) * Mathf.PI * 2f;
                        float lx = SignedPow(Mathf.Cos(a), exp) * sc.Rx;
                        float lz = SignedPow(Mathf.Sin(a), exp) * sc.Rz;
                        pos[r, k] = sc.Center + new Vector3(lx, 0f, lz);
                    }
                }

                for (int r = 0; r < rings - 1; r++)
                {
                    float v0 = r / (float)(rings - 1) * 2.5f;
                    float v1 = (r + 1) / (float)(rings - 1) * 2.5f;
                    for (int k = 0; k < radialSegs; k++)
                    {
                        int kn = (k + 1) % radialSegs;
                        float u0 = k / (float)radialSegs * 2.5f;
                        float u1 = (k + 1) / (float)radialSegs * 2.5f;

                        Vector3 p00 = pos[r, k], p01 = pos[r, kn], p10 = pos[r + 1, k], p11 = pos[r + 1, kn];
                        Vector3 outward = ((p00 + p01 + p10 + p11) * 0.25f) - (secs[r].Center + secs[r + 1].Center) * 0.5f;
                        if (Vector3.Dot(Vector3.Cross(p01 - p00, p11 - p00), outward) >= 0f)
                        {
                            AddTriRaw(s, p00, p01, p11, new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1));
                            AddTriRaw(s, p00, p11, p10, new Vector2(u0, v0), new Vector2(u1, v1), new Vector2(u0, v1));
                        }
                        else
                        {
                            AddTriRaw(s, p00, p11, p01, new Vector2(u0, v0), new Vector2(u1, v1), new Vector2(u1, v0));
                            AddTriRaw(s, p00, p10, p11, new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1));
                        }
                    }
                }

                if (capStart)
                {
                    Vector3 c = secs[0].Center;
                    Vector3 dir = (secs[0].Center - secs[1].Center).normalized;
                    for (int k = 0; k < radialSegs; k++)
                    {
                        int kn = (k + 1) % radialSegs;
                        if (Vector3.Dot(Vector3.Cross(pos[0, k] - c, pos[0, kn] - c), dir) >= 0f)
                            AddTriRaw(s, c, pos[0, k], pos[0, kn], Vector2.zero, Vector2.right, Vector2.up);
                        else
                            AddTriRaw(s, c, pos[0, kn], pos[0, k], Vector2.zero, Vector2.up, Vector2.right);
                    }
                }
                if (capEnd)
                {
                    int last = rings - 1;
                    Vector3 c = secs[last].Center;
                    Vector3 dir = (secs[last].Center - secs[last - 1].Center).normalized;
                    for (int k = 0; k < radialSegs; k++)
                    {
                        int kn = (k + 1) % radialSegs;
                        if (Vector3.Dot(Vector3.Cross(pos[last, k] - c, pos[last, kn] - c), dir) >= 0f)
                            AddTriRaw(s, c, pos[last, k], pos[last, kn], Vector2.zero, Vector2.right, Vector2.up);
                        else
                            AddTriRaw(s, c, pos[last, kn], pos[last, k], Vector2.zero, Vector2.up, Vector2.right);
                    }
                }
            }

            public void AddSmoothCylinder(Material mat, Vector3 p0, Vector3 p1, float r0, float r1, int segs = 28)
            {
                Vector3 d = p1 - p0;
                float len = d.magnitude;
                if (len < 1e-5f) return;
                int s = Sub(mat);
                Quaternion q = Quaternion.LookRotation(d / len, Mathf.Abs(Vector3.Dot(d / len, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up);
                Vector3[] a0 = new Vector3[segs], a1 = new Vector3[segs];
                for (int k = 0; k < segs; k++)
                {
                    float a = (k / (float)segs) * Mathf.PI * 2f;
                    Vector3 rad = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                    a0[k] = p0 + q * (rad * r0);
                    a1[k] = p1 + q * (rad * r1);
                }
                for (int k = 0; k < segs; k++)
                {
                    int kn = (k + 1) % segs;
                    float u0 = k / (float)segs, u1 = (k + 1) / (float)segs;
                    AddTriRaw(s, a0[k], a0[kn], a1[kn], new Vector2(u0, 0f), new Vector2(u1, 0f), new Vector2(u1, 1f));
                    AddTriRaw(s, a0[k], a1[kn], a1[k],  new Vector2(u0, 0f), new Vector2(u1, 1f), new Vector2(u0, 1f));
                    AddTriRaw(s, p0, a0[kn], a0[k], Vector2.zero, Vector2.right, Vector2.up);
                    AddTriRaw(s, p1, a1[k], a1[kn], Vector2.zero, Vector2.right, Vector2.up);
                }
            }

            public void AddSmoothSphere(Material mat, Vector3 center, Vector3 radii, int lat = 16, int lon = 28)
            {
                AddSmoothPillowBox(mat, center, radii * 2f, roundness: 1.0f, Quaternion.identity, lon, lat);
            }

            private static float SignedPow(float v, float p) => Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), p);

            private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
            {
                float t2 = t * t, t3 = t2 * t;
                return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
            }

            private static float CatmullRom(float p0, float p1, float p2, float p3, float t)
            {
                float t2 = t * t, t3 = t2 * t;
                return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
            }

            /// <summary>
            /// Builds mesh with area-weighted smooth crease-angle normal welding (eliminates every faceted polygon seam!).
            /// </summary>
            public Mesh BuildSmooth(string meshName, out Material[] outMats, float creaseAngleDeg = 68f)
            {
                int vc = verts.Count;
                Vector3[] triNormals = new Vector3[vc / 3];
                float[] triWeights = new float[vc / 3];

                // Hash quantized vertex positions to weld normals across shared spatial positions cleanly!
                var posBuckets = new Dictionary<long, List<int>>(vc);
                for (int i = 0; i < vc; i++)
                {
                    long key = QuantizePos(verts[i]);
                    if (!posBuckets.TryGetValue(key, out List<int> list))
                    {
                        list = new List<int>(6);
                        posBuckets[key] = list;
                    }
                    list.Add(i);
                }

                for (int t = 0; t < vc; t += 3)
                {
                    Vector3 cross = Vector3.Cross(verts[t + 1] - verts[t], verts[t + 2] - verts[t]);
                    float area = cross.magnitude;
                    triNormals[t / 3] = area > 1e-8f ? (cross / area) : Vector3.up;
                    triWeights[t / 3] = area;
                }

                float cosThresh = Mathf.Cos(creaseAngleDeg * Mathf.Deg2Rad);
                Vector3[] smoothNorms = new Vector3[vc];
                for (int i = 0; i < vc; i++)
                {
                    int myTri = i / 3;
                    Vector3 baseN = triNormals[myTri];
                    Vector3 accum = baseN * Mathf.Max(1e-6f, triWeights[myTri]);

                    List<int> bucket = posBuckets[QuantizePos(verts[i])];
                    for (int b = 0; b < bucket.Count; b++)
                    {
                        int otherIdx = bucket[b];
                        if (otherIdx == i) continue;
                        int otherTri = otherIdx / 3;
                        Vector3 on = triNormals[otherTri];
                        if (Vector3.Dot(baseN, on) >= cosThresh)
                            accum += on * triWeights[otherTri];
                    }
                    smoothNorms[i] = accum.sqrMagnitude > 1e-10f ? accum.normalized : baseN;
                }

                Mesh m = new Mesh { name = meshName };
                if (vc > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(verts);
                m.SetNormals(smoothNorms);
                m.SetUVs(0, uvs);
                m.subMeshCount = tris.Count;
                for (int i = 0; i < tris.Count; i++) m.SetTriangles(tris[i], i);
                m.RecalculateBounds();
                m.RecalculateTangents();
                outMats = mats.ToArray();
                return m;
            }

            private static long QuantizePos(Vector3 v)
            {
                long x = (long)Mathf.RoundToInt(v.x * 2000f) + 500000L;
                long y = (long)Mathf.RoundToInt(v.y * 2000f) + 500000L;
                long z = (long)Mathf.RoundToInt(v.z * 2000f) + 500000L;
                return (x << 40) ^ (y << 20) ^ z;
            }
        }

        // =========================================================================
        // ONE-CLICK MENU: BUILD SMOOTH OPERATOR + APPLY WEAPONS & CHARACTER IN-GAME!
        // =========================================================================
        [MenuItem("AugmentedFPS/Art/Build Operator & Apply Weapons + Character In-Game")]
        public static void BuildOperatorAndApplyEverything()
        {
            Directory.CreateDirectory(CharRoot);
            Directory.CreateDirectory(MeshRoot);
            Directory.CreateDirectory(TexRoot);
            Directory.CreateDirectory(MatRoot);

            CharPalette pal = CreateCharacterPalette();
            GameObject opPrefab = BuildAndSaveTacticalOperator(pal);

            ApplyWeaponsToWeaponData();
            ApplyCharacterToSceneAndNetworkPrefab(opPrefab);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            string artifactDir = @"C:\Users\hss19\.gemini\antigravity\brain\afccedbd-9db4-4d6e-82fa-ed5548267299";
            if (!Directory.Exists(artifactDir)) artifactDir = Path.Combine(Application.dataPath, "..", "WeaponPreviews");
            Directory.CreateDirectory(artifactDir);

            GameObject reloadedOp = AssetDatabase.LoadAssetAtPath<GameObject>(OperatorPrefabPath);
            RenderCharacterShowcaseSheet(reloadedOp, Path.Combine(artifactDir, "preview_Character_Operator.png"));

            Debug.Log("[TacticalCharacterGenerator] Rebuilt high-smoothness TacticalOperator, updated DuelBot & NetworkPlayerPrefab, and rendered preview!");
        }

        // =========================================================================
        // BUILD HIGH-SMOOTHNESS SCULPTED 1.80m SPECIAL FORCES OPERATOR
        // =========================================================================
        private static GameObject BuildAndSaveTacticalOperator(CharPalette p)
        {
            GameObject root = new GameObject("TacticalOperator");
            TacticalCharacterAnimator anim = root.AddComponent<TacticalCharacterAnimator>();

            // --- 1. HIPS / PELVIS + PADDED BATTLE BELT + POUCHES ---
            Transform hips = MakeBone(root.transform, "Hips", new Vector3(0f, 0.94f, 0f));
            SmoothPartBuilder bHips = new SmoothPartBuilder();
            bHips.AddSmoothLoft(p.UniformRipstop, new[]
            {
                new LoftSec(new Vector3(0f, -0.11f, -0.005f), 0.166f, 0.120f, 2.2f),
                new LoftSec(new Vector3(0f, -0.03f, -0.002f), 0.178f, 0.126f, 2.3f),
                new LoftSec(new Vector3(0f,  0.07f,  0.000f), 0.170f, 0.118f, 2.3f)
            }, 36, 3);
            // Smooth padded battle belt & rounded Cobra buckle & organic stuffed hip pouches
            bHips.AddSmoothLoft(p.VestCordura, new[]
            {
                new LoftSec(new Vector3(0f, 0.005f, 0f), 0.184f, 0.132f, 2.4f),
                new LoftSec(new Vector3(0f, 0.038f, 0f), 0.190f, 0.138f, 2.5f),
                new LoftSec(new Vector3(0f, 0.070f, 0f), 0.184f, 0.132f, 2.4f)
            }, 36, 2);
            bHips.AddSmoothPillowBox(p.MetalHardware, new Vector3(0f, 0.038f, 0.138f), new Vector3(0.068f, 0.044f, 0.022f), 0.28f);
            bHips.AddSmoothPillowBox(p.VestCordura, new Vector3(-0.188f, 0.025f,  0.010f), new Vector3(0.052f, 0.098f, 0.092f), 0.45f);
            bHips.AddSmoothPillowBox(p.VestCordura, new Vector3( 0.000f, 0.022f, -0.146f), new Vector3(0.155f, 0.088f, 0.064f), 0.50f);
            AttachMesh(hips, "Op_Hips", bHips);

            // --- 2. LOWER SPINE / WAIST + CUMMERBUND ---
            Transform spineLower = MakeBone(hips, "SpineLower", new Vector3(0f, 0.10f, 0f));
            SmoothPartBuilder bSpine = new SmoothPartBuilder();
            bSpine.AddSmoothLoft(p.UniformRipstop, new[]
            {
                new LoftSec(new Vector3(0f, -0.04f, 0f), 0.166f, 0.116f, 2.2f),
                new LoftSec(new Vector3(0f,  0.07f, 0f), 0.174f, 0.124f, 2.2f),
                new LoftSec(new Vector3(0f,  0.18f, 0f), 0.188f, 0.132f, 2.2f)
            }, 36, 3);
            bSpine.AddSmoothPillowBox(p.VestCordura, new Vector3( 0.180f, 0.08f, 0.00f), new Vector3(0.036f, 0.125f, 0.165f), 0.45f);
            bSpine.AddSmoothPillowBox(p.VestCordura, new Vector3(-0.180f, 0.08f, 0.00f), new Vector3(0.036f, 0.125f, 0.165f), 0.45f);
            AttachMesh(spineLower, "Op_SpineLower", bSpine);

            // --- 3. CHEST / ANATOMICAL UPPER TORSO + PADDED JPC PLATE CARRIER + STUFFED POUCHES + ASSAULT PACK ---
            Transform chest = MakeBone(spineLower, "Chest", new Vector3(0f, 0.17f, 0f));
            SmoothPartBuilder bChest = new SmoothPartBuilder();
            bChest.AddSmoothLoft(p.UniformRipstop, new[]
            {
                new LoftSec(new Vector3(0f, -0.03f,  0.000f), 0.184f, 0.128f, 2.2f),
                new LoftSec(new Vector3(0f,  0.08f,  0.006f), 0.212f, 0.140f, 2.1f), // broad lat/chest taper
                new LoftSec(new Vector3(0f,  0.19f,  0.002f), 0.205f, 0.130f, 2.1f),
                new LoftSec(new Vector3(0f,  0.245f, -0.004f), 0.135f, 0.100f, 2.0f), // trapezius slope
                new LoftSec(new Vector3(0f,  0.275f, -0.005f), 0.080f, 0.076f, 2.0f)
            }, 36, 3);
            // Smooth curved SAPI ballistic plate carrier (zero blocky slabs!)
            bChest.AddSmoothPillowBox(p.VestCordura, new Vector3(0f, 0.095f,  0.128f), new Vector3(0.285f, 0.305f, 0.068f), 0.42f);
            bChest.AddSmoothPillowBox(p.VestCordura, new Vector3(0f, 0.095f, -0.126f), new Vector3(0.280f, 0.308f, 0.068f), 0.42f);
            // Padded ballistic shoulder straps conforming over trapezius
            bChest.AddSmoothPillowBox(p.VestCordura, new Vector3(-0.118f, 0.228f, 0.00f), new Vector3(0.072f, 0.044f, 0.248f), 0.52f);
            bChest.AddSmoothPillowBox(p.VestCordura, new Vector3( 0.118f, 0.228f, 0.00f), new Vector3(0.072f, 0.044f, 0.248f), 0.52f);
            // 3x Stuffed Cordura Rifle Mag Pouches + Admin Pouch
            for (int m = -1; m <= 1; m++)
            {
                bChest.AddSmoothPillowBox(p.VestCordura,  new Vector3(m * 0.080f, 0.025f, 0.166f), new Vector3(0.068f, 0.130f, 0.048f), 0.45f);
                bChest.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(m * 0.080f, 0.096f, 0.168f), new Vector3(0.048f, 0.028f, 0.028f), 0.32f);
            }
            bChest.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(0f, 0.166f, 0.162f), new Vector3(0.155f, 0.062f, 0.026f), 0.38f);
            // Tactical PRC-152 Radio + Whip Antenna + Rounded Assault Hydration Pack
            bChest.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(-0.135f, 0.085f, -0.166f), new Vector3(0.058f, 0.145f, 0.048f), 0.35f);
            bChest.AddSmoothCylinder(p.MetalHardware, new Vector3(-0.145f, 0.155f, -0.168f), new Vector3(-0.170f, 0.425f, -0.195f), 0.0034f, 0.0018f, 12);
            bChest.AddSmoothPillowBox(p.VestCordura,  new Vector3(0.018f, 0.080f, -0.188f), new Vector3(0.220f, 0.290f, 0.105f), 0.52f);
            bChest.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(0.018f, 0.025f, -0.240f), new Vector3(0.165f, 0.122f, 0.038f), 0.48f);
            AttachMesh(chest, "Op_Chest", bChest);

            // --- 4. NECK + SCULPTED HEAD (Silky-Smooth FAST Helmet + GPNVG-18 + ComTac + Curved Goggles!) ---
            Transform neck = MakeBone(chest, "Neck", new Vector3(0f, 0.255f, 0f));
            SmoothPartBuilder bNeck = new SmoothPartBuilder();
            bNeck.AddSmoothLoft(p.BalaclavaDark, new[]
            {
                new LoftSec(new Vector3(0f, -0.025f, 0f), 0.072f, 0.070f, 2.0f),
                new LoftSec(new Vector3(0f,  0.030f, 0f), 0.062f, 0.064f, 2.0f),
                new LoftSec(new Vector3(0f,  0.075f, 0f), 0.060f, 0.064f, 2.0f)
            }, 30, 2);
            AttachMesh(neck, "Op_Neck", bNeck);

            Transform head = MakeBone(neck, "Head", new Vector3(0f, 0.065f, 0.005f));
            SmoothPartBuilder bHead = new SmoothPartBuilder();
            // Sculpted balaclava human head (jaw -> cheekbones -> nose bridge -> smooth cranium)
            bHead.AddSmoothLoft(p.BalaclavaDark, new[]
            {
                new LoftSec(new Vector3(0f, -0.028f,  0.016f), 0.056f, 0.072f, 2.1f), // chin
                new LoftSec(new Vector3(0f,  0.018f,  0.012f), 0.074f, 0.090f, 2.0f), // jawline
                new LoftSec(new Vector3(0f,  0.064f,  0.006f), 0.084f, 0.098f, 2.0f), // cheeks/eyes
                new LoftSec(new Vector3(0f,  0.122f, -0.004f), 0.088f, 0.104f, 2.0f), // temple
                new LoftSec(new Vector3(0f,  0.172f, -0.008f), 0.066f, 0.080f, 2.0f),
                new LoftSec(new Vector3(0f,  0.194f, -0.008f), 0.028f, 0.036f, 2.0f)
            }, 36, 3);
            // Subtle nose bridge & contoured breathing mask panel
            bHead.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(0f, 0.020f, 0.086f), new Vector3(0.086f, 0.068f, 0.044f), 0.72f);

            // Silky-Smooth Ops-Core FAST High-Cut Ballistic Helmet Dome (36x18 subdivided spline!)
            bHead.AddSmoothLoft(p.HelmetMatte, new[]
            {
                new LoftSec(new Vector3(0f, 0.086f, -0.014f), 0.102f, 0.118f, 2.1f),
                new LoftSec(new Vector3(0f, 0.116f, -0.010f), 0.109f, 0.125f, 2.05f),
                new LoftSec(new Vector3(0f, 0.155f, -0.008f), 0.104f, 0.120f, 2.0f),
                new LoftSec(new Vector3(0f, 0.190f, -0.008f), 0.082f, 0.096f, 2.0f),
                new LoftSec(new Vector3(0f, 0.212f, -0.009f), 0.042f, 0.050f, 2.0f),
                new LoftSec(new Vector3(0f, 0.220f, -0.009f), 0.012f, 0.015f, 2.0f)
            }, 40, 3);
            bHead.AddSmoothPillowBox(p.ArmorPolymer, new Vector3( 0.104f, 0.112f, -0.005f), new Vector3(0.018f, 0.032f, 0.125f), 0.40f);
            bHead.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(-0.104f, 0.112f, -0.005f), new Vector3(0.018f, 0.032f, 0.125f), 0.40f);
            bHead.AddSmoothPillowBox(p.VestCordura,  new Vector3(0f, 0.098f, -0.124f), new Vector3(0.092f, 0.056f, 0.040f), 0.50f);
            // ComTac Hearing Protection Earcups + Boom Mic
            bHead.AddSmoothSphere(p.ArmorPolymer, new Vector3( 0.096f, 0.062f, -0.008f), new Vector3(0.025f, 0.042f, 0.035f), 14, 24);
            bHead.AddSmoothSphere(p.ArmorPolymer, new Vector3(-0.096f, 0.062f, -0.008f), new Vector3(0.025f, 0.042f, 0.035f), 14, 24);
            bHead.AddSmoothCylinder(p.MetalHardware, new Vector3(-0.096f, 0.040f, 0.010f), new Vector3(-0.042f, 0.008f, 0.094f), 0.0032f, 0.0038f, 12);
            // Smooth Wrap-Around Ballistic Goggles + Reflective Amber Curved Lens!
            bHead.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(0f, 0.072f, 0.094f), new Vector3(0.152f, 0.058f, 0.042f), 0.58f);
            bHead.AddSmoothPillowBox(p.VisorAmber,   new Vector3(0f, 0.072f, 0.106f), new Vector3(0.136f, 0.044f, 0.026f), 0.65f);
            // GPNVG-18 Quad-Tube Panoramic Night Vision Goggles (High-Segment Smooth Cylinders!)
            bHead.AddSmoothPillowBox(p.MetalHardware, new Vector3(0f, 0.142f, 0.118f), new Vector3(0.044f, 0.046f, 0.028f), 0.35f);
            bHead.AddSmoothPillowBox(p.ArmorPolymer,  new Vector3(0f, 0.160f, 0.155f), new Vector3(0.134f, 0.026f, 0.042f), 0.42f);
            foreach (float nx in new[] { -0.056f, -0.020f, 0.020f, 0.056f })
            {
                Vector3 nStart = new Vector3(nx, 0.165f, 0.142f);
                Vector3 nEnd   = new Vector3(nx * 1.08f, 0.182f, 0.214f);
                bHead.AddSmoothCylinder(p.ArmorPolymer, nStart, nEnd, 0.0135f, 0.0145f, 24);
                bHead.AddSmoothCylinder(p.NvgLens, nEnd, nEnd + new Vector3(0f, 0.001f, 0.004f), 0.0112f, 0.0112f, 24);
            }
            AttachMesh(head, "Op_Head", bHead);

            // --- 5. SMOOTH ANATOMICAL ARMS & GLOVED HANDS ---
            Transform shL = MakeBone(chest, "ShoulderL", new Vector3(-0.224f, 0.175f, 0f));
            BuildUpperArmMesh(shL, "Op_UpperArmL", p, -1f);
            Transform elL = MakeBone(shL, "ElbowL", new Vector3(0f, -0.285f, 0f));
            BuildForearmAndHandMesh(elL, "Op_ForearmL", p, -1f);

            Transform shR = MakeBone(chest, "ShoulderR", new Vector3(0.224f, 0.175f, 0f));
            BuildUpperArmMesh(shR, "Op_UpperArmR", p, 1f);
            Transform elR = MakeBone(shR, "ElbowR", new Vector3(0f, -0.285f, 0f));
            BuildForearmAndHandMesh(elR, "Op_ForearmR", p, 1f);

            Transform wSock = MakeBone(chest, "WeaponSocket", new Vector3(0.115f, 0.075f, 0.255f));
            wSock.localRotation = Quaternion.identity;
            Transform muzzle = MakeBone(wSock, "RemoteMuzzle", new Vector3(0f, 0.04f, 0.56f));

            // --- 6. SMOOTH ANATOMICAL LEGS, MOLDED KNEE PADS & CONTOURED COMBAT BOOTS ---
            Transform hipL = MakeBone(hips, "HipL", new Vector3(-0.105f, -0.04f, 0f));
            BuildThighMesh(hipL, "Op_ThighL", p, -1f, withHolster: false);
            Transform kneeL = MakeBone(hipL, "KneeL", new Vector3(0f, -0.43f, 0f));
            BuildShinMesh(kneeL, "Op_ShinL", p);
            Transform footL = MakeBone(kneeL, "FootL", new Vector3(0f, -0.40f, 0f));
            BuildBootMesh(footL, "Op_FootL", p);

            Transform hipR = MakeBone(hips, "HipR", new Vector3(0.105f, -0.04f, 0f));
            BuildThighMesh(hipR, "Op_ThighR", p, 1f, withHolster: true);
            Transform kneeR = MakeBone(hipR, "KneeR", new Vector3(0f, -0.43f, 0f));
            BuildShinMesh(kneeR, "Op_ShinR", p);
            Transform footR = MakeBone(kneeR, "FootR", new Vector3(0f, -0.40f, 0f));
            BuildBootMesh(footR, "Op_FootR", p);

            anim.hips = hips; anim.spineLower = spineLower; anim.chest = chest; anim.neck = neck; anim.head = head;
            anim.shoulderL = shL; anim.elbowL = elL; anim.shoulderR = shR; anim.elbowR = elR;
            anim.hipL = hipL; anim.kneeL = kneeL; anim.footL = footL;
            anim.hipR = hipR; anim.kneeR = kneeR; anim.footR = footR;
            anim.weaponSocket = wSock; anim.muzzlePoint = muzzle;

            AssetDatabase.SaveAssets();
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, OperatorPrefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static void BuildUpperArmMesh(Transform bone, string name, CharPalette p, float side)
        {
            SmoothPartBuilder b = new SmoothPartBuilder();
            b.AddSmoothSphere(p.UniformRipstop, Vector3.zero, new Vector3(0.076f, 0.080f, 0.076f), 14, 24);
            // Smooth contoured ballistic shoulder pad hugging the deltoid
            b.AddSmoothLoft(p.VestCordura, new[]
            {
                new LoftSec(new Vector3(side * 0.014f,  0.025f, 0f), 0.068f, 0.064f, 2.2f),
                new LoftSec(new Vector3(side * 0.024f, -0.045f, 0f), 0.066f, 0.065f, 2.2f),
                new LoftSec(new Vector3(side * 0.015f, -0.108f, 0f), 0.056f, 0.056f, 2.1f)
            }, 32, 2);
            // Anatomical bicep/tricep taper
            b.AddSmoothLoft(p.UniformRipstop, new[]
            {
                new LoftSec(new Vector3(0f,  0.00f,  0.000f), 0.070f, 0.070f, 2.0f),
                new LoftSec(new Vector3(0f, -0.12f,  0.004f), 0.062f, 0.065f, 2.0f),
                new LoftSec(new Vector3(0f, -0.22f,  0.002f), 0.055f, 0.057f, 2.0f),
                new LoftSec(new Vector3(0f, -0.285f, 0.000f), 0.054f, 0.054f, 2.0f)
            }, 32, 3);
            b.AddSmoothSphere(p.UniformRipstop, new Vector3(0f, -0.285f, 0f), new Vector3(0.055f, 0.055f, 0.055f), 12, 22);
            AttachMesh(bone, name, b);
        }

        private static void BuildForearmAndHandMesh(Transform bone, string name, CharPalette p, float side)
        {
            SmoothPartBuilder b = new SmoothPartBuilder();
            b.AddSmoothSphere(p.UniformRipstop, Vector3.zero, new Vector3(0.054f, 0.054f, 0.054f), 12, 22);
            b.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(0f, -0.015f, -0.044f), new Vector3(0.066f, 0.078f, 0.032f), 0.65f);
            b.AddSmoothLoft(p.UniformRipstop, new[]
            {
                new LoftSec(new Vector3(0f,  0.00f, 0f), 0.054f, 0.056f, 2.0f),
                new LoftSec(new Vector3(0f, -0.08f, 0f), 0.052f, 0.054f, 2.0f),
                new LoftSec(new Vector3(0f, -0.18f, 0f), 0.043f, 0.045f, 2.0f),
                new LoftSec(new Vector3(0f, -0.24f, 0f), 0.038f, 0.040f, 2.1f)
            }, 30, 3);
            if (side < 0f)
                b.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(0f, -0.21f, 0.036f), new Vector3(0.044f, 0.044f, 0.022f), 0.45f);
            // Smooth contoured gloved tactical hand + rounded knuckle armor
            b.AddSmoothLoft(p.LeatherDark, new[]
            {
                new LoftSec(new Vector3(0f, -0.235f, 0.000f), 0.038f, 0.032f, 2.2f),
                new LoftSec(new Vector3(0f, -0.285f, 0.008f), 0.045f, 0.031f, 2.3f),
                new LoftSec(new Vector3(0f, -0.330f, 0.016f), 0.038f, 0.025f, 2.2f),
                new LoftSec(new Vector3(0f, -0.345f, 0.018f), 0.022f, 0.015f, 2.0f)
            }, 26, 2);
            b.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(0f, -0.288f, 0.026f), new Vector3(0.076f, 0.024f, 0.020f), 0.60f);
            AttachMesh(bone, name, b);
        }

        private static void BuildThighMesh(Transform bone, string name, CharPalette p, float side, bool withHolster)
        {
            SmoothPartBuilder b = new SmoothPartBuilder();
            b.AddSmoothSphere(p.UniformRipstop, Vector3.zero, new Vector3(0.096f, 0.096f, 0.096f), 14, 24);
            b.AddSmoothLoft(p.UniformRipstop, new[]
            {
                new LoftSec(new Vector3(0f,  0.00f,  0.000f), 0.096f, 0.098f, 2.1f),
                new LoftSec(new Vector3(0f, -0.14f,  0.008f), 0.092f, 0.098f, 2.1f), // natural quadriceps fullness
                new LoftSec(new Vector3(0f, -0.30f,  0.004f), 0.080f, 0.084f, 2.0f),
                new LoftSec(new Vector3(0f, -0.43f,  0.000f), 0.072f, 0.074f, 2.0f)
            }, 34, 3);
            if (withHolster)
            {
                b.AddSmoothLoft(p.ArmorPolymer, new[]
                {
                    new LoftSec(new Vector3(0f, -0.135f, 0.006f), 0.095f, 0.100f, 2.1f),
                    new LoftSec(new Vector3(0f, -0.175f, 0.006f), 0.095f, 0.100f, 2.1f)
                }, 32, 1);
                b.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(side * 0.096f, -0.18f, 0.012f), new Vector3(0.056f, 0.175f, 0.094f), 0.42f);
            }
            else
            {
                b.AddSmoothPillowBox(p.VestCordura, new Vector3(side * 0.084f, -0.19f, 0.008f), new Vector3(0.040f, 0.165f, 0.118f), 0.50f);
            }
            AttachMesh(bone, name, b);
        }

        private static void BuildShinMesh(Transform bone, string name, CharPalette p)
        {
            SmoothPartBuilder b = new SmoothPartBuilder();
            b.AddSmoothSphere(p.UniformRipstop, Vector3.zero, new Vector3(0.074f, 0.074f, 0.074f), 14, 24);
            // Smooth organic molded Crye Hard-Shell Tactical Knee Pad!
            b.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(0f, -0.015f, 0.066f), new Vector3(0.096f, 0.120f, 0.044f), 0.65f);
            b.AddSmoothLoft(p.UniformRipstop, new[]
            {
                new LoftSec(new Vector3(0f,  0.00f,  0.000f), 0.072f, 0.074f, 2.0f),
                new LoftSec(new Vector3(0f, -0.13f, -0.012f), 0.070f, 0.079f, 2.0f), // sculpted calf muscle curve
                new LoftSec(new Vector3(0f, -0.28f, -0.006f), 0.058f, 0.064f, 2.0f),
                new LoftSec(new Vector3(0f, -0.40f,  0.000f), 0.056f, 0.060f, 2.1f)
            }, 32, 3);
            AttachMesh(bone, name, b);
        }

        private static void BuildBootMesh(Transform bone, string name, CharPalette p)
        {
            SmoothPartBuilder b = new SmoothPartBuilder();
            // Smooth contoured tactical combat boot (padded ankle collar -> rounded vamp -> rounded Vibram sole!)
            b.AddSmoothLoft(p.LeatherDark, new[]
            {
                new LoftSec(new Vector3(0f,  0.055f, 0.000f), 0.058f, 0.062f, 2.1f),
                new LoftSec(new Vector3(0f, -0.015f, 0.012f), 0.059f, 0.075f, 2.2f),
                new LoftSec(new Vector3(0f, -0.062f, 0.048f), 0.060f, 0.134f, 2.4f),
                new LoftSec(new Vector3(0f, -0.075f, 0.048f), 0.058f, 0.132f, 2.4f)
            }, 30, 3);
            b.AddSmoothPillowBox(p.ArmorPolymer, new Vector3(0f, -0.082f, 0.050f), new Vector3(0.118f, 0.036f, 0.272f), 0.48f);
            AttachMesh(bone, name, b);
        }

        private static Transform MakeBone(Transform parent, string name, Vector3 localPos)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            return go.transform;
        }

        private static void AttachMesh(Transform bone, string assetName, SmoothPartBuilder builder)
        {
            string path = $"{MeshRoot}/{assetName}.asset";
            Mesh built = builder.BuildSmooth(assetName, out Material[] mats, creaseAngleDeg: 72f);
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                existing.Clear();
                existing.indexFormat = built.indexFormat;
                existing.SetVertices(built.vertices);
                existing.SetNormals(built.normals);
                existing.SetUVs(0, built.uv);
                existing.SetTangents(built.tangents);
                existing.subMeshCount = built.subMeshCount;
                for (int i = 0; i < built.subMeshCount; i++) existing.SetTriangles(built.GetTriangles(i), i);
                existing.RecalculateBounds();
                existing.name = assetName;
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(built);
                built = existing;
            }
            else
            {
                AssetDatabase.CreateAsset(built, path);
            }

            MeshFilter mf = bone.gameObject.AddComponent<MeshFilter>();
            mf.sharedMesh = built;
            MeshRenderer mr = bone.gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
        }

        // =========================================================================
        // APPLY 3 NEW WEAPONS & OPERATOR CHARACTER INTO SCENE + NETWORK PREFAB
        // =========================================================================
        private static void ApplyWeaponsToWeaponData()
        {
            WeaponData ar = AssetDatabase.LoadAssetAtPath<WeaponData>("Assets/Data/Weapons/AR_M4A1.asset");
            GameObject eotech = ar != null ? ar.customOpticPrefab : null;
            if (eotech == null)
            {
                string[] guids = AssetDatabase.FindAssets("exps3 t:GameObject");
                if (guids.Length > 0) eotech = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guids[0]));
            }

            WeaponData lmg = AssetDatabase.LoadAssetAtPath<WeaponData>("Assets/Data/Weapons/LMG_M249.asset");
            GameObject lmgPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Weapons/LMG/LMG_M249_SAW.prefab");
            if (lmg != null && lmgPrefab != null)
            {
                lmg.customGunPrefab = lmgPrefab;
                lmg.customGunMaterial = null;
                lmg.customGunEulerOffset = Vector3.zero;
                lmg.customGunTargetLength = 0.94f;
                lmg.hideSubmeshNames = new[] { "IronSights" };
                lmg.muzzleHeightRatio = 0.72f;
                if (eotech != null) lmg.customOpticPrefab = eotech;
                lmg.customOpticTargetLength = 0.095f;
                lmg.customOpticEulerOffset = new Vector3(0f, 180f, 0f);
                lmg.customOpticRailOffset = new Vector3(0f, -0.012f, -0.07f);
                lmg.customEyeReliefZ = 0.22f;
                lmg.hipOffset = new Vector3(0.24f, -0.20f, 0.36f);
                EditorUtility.SetDirty(lmg);
            }

            WeaponData dmr = AssetDatabase.LoadAssetAtPath<WeaponData>("Assets/Data/Weapons/DMR_MK14.asset");
            GameObject dmrPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Weapons/DMR/DMR_MK14_EBR.prefab");
            if (dmr != null && dmrPrefab != null)
            {
                dmr.customGunPrefab = dmrPrefab;
                dmr.customGunMaterial = null;
                dmr.customGunEulerOffset = Vector3.zero;
                dmr.customGunTargetLength = 0.96f;
                dmr.hideSubmeshNames = new[] { "IronSights" };
                dmr.muzzleHeightRatio = 0.74f;
                if (eotech != null) dmr.customOpticPrefab = eotech;
                dmr.customOpticTargetLength = 0.092f;
                dmr.customOpticEulerOffset = new Vector3(0f, 180f, 0f);
                dmr.customOpticRailOffset = new Vector3(0f, -0.005f, -0.09f);
                dmr.customEyeReliefZ = 0.21f;
                dmr.hipOffset = new Vector3(0.22f, -0.19f, 0.36f);
                EditorUtility.SetDirty(dmr);
            }

            WeaponData sr = AssetDatabase.LoadAssetAtPath<WeaponData>("Assets/Data/Weapons/SR_AX50.asset");
            GameObject srPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Weapons/SR/SR_AX50.prefab");
            if (sr != null && srPrefab != null)
            {
                sr.customGunPrefab = srPrefab;
                sr.customGunMaterial = null;
                sr.customGunEulerOffset = Vector3.zero;
                sr.customGunTargetLength = 1.12f;
                sr.hideSubmeshNames = new[] { "DefaultScope" };
                sr.muzzleHeightRatio = 0.62f;
                if (eotech != null) sr.customOpticPrefab = eotech;
                sr.customOpticTargetLength = 0.092f;
                sr.customOpticEulerOffset = new Vector3(0f, 180f, 0f);
                sr.customOpticRailOffset = new Vector3(0f, -0.006f, -0.08f);
                sr.customEyeReliefZ = 0.22f;
                sr.hipOffset = new Vector3(0.24f, -0.20f, 0.38f);
                EditorUtility.SetDirty(sr);
            }
        }

        private static void ApplyCharacterToSceneAndNetworkPrefab(GameObject opPrefab)
        {
            void PurgeExistingOperators(Transform actorRoot, GameObject trackedVisual)
            {
                if (trackedVisual != null)
                    UnityEngine.Object.DestroyImmediate(trackedVisual);
                for (int i = actorRoot.childCount - 1; i >= 0; i--)
                {
                    Transform ch = actorRoot.GetChild(i);
                    if (ch.GetComponent<TacticalCharacterAnimator>() != null ||
                        ch.name.Equals("TacticalOperator", StringComparison.OrdinalIgnoreCase) ||
                        ch.name.Equals("BotVisuals", StringComparison.OrdinalIgnoreCase) ||
                        ch.name.Equals("ThirdPersonVisuals", StringComparison.OrdinalIgnoreCase))
                    {
                        UnityEngine.Object.DestroyImmediate(ch.gameObject);
                    }
                }
            }

            var scene = EditorSceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                DuelBotAI bot = UnityEngine.Object.FindObjectOfType<DuelBotAI>(true);
                if (bot != null)
                {
                    PurgeExistingOperators(bot.transform, bot.visualRoot != null ? bot.visualRoot.gameObject : null);

                    GameObject opInst = (GameObject)PrefabUtility.InstantiatePrefab(opPrefab, bot.transform);
                    opInst.name = "BotVisuals";
                    opInst.transform.localPosition = Vector3.zero;
                    opInst.transform.localRotation = Quaternion.identity;
                    opInst.transform.localScale = Vector3.one;

                    TacticalCharacterAnimator ca = opInst.GetComponent<TacticalCharacterAnimator>();
                    bot.visualRoot = opInst.transform;
                    bot.characterAnimator = ca;
                    if (bot.weaponController != null && ca != null && ca.muzzlePoint != null)
                        bot.weaponController.worldMuzzleFallback = ca.muzzlePoint;

                    EditorUtility.SetDirty(bot);
                    EditorSceneManager.MarkSceneDirty(scene);
                    EditorSceneManager.SaveScene(scene);
                }
            }

            const string netPrefabPath = "Assets/Prefabs/NetworkPlayerPrefab.prefab";
            if (File.Exists(Path.GetFullPath(netPrefabPath)))
            {
                GameObject contents = PrefabUtility.LoadPrefabContents(netPrefabPath);
                try
                {
                    NetworkPlayerController npc = contents.GetComponent<NetworkPlayerController>();
                    if (npc != null)
                    {
                        PurgeExistingOperators(contents.transform, npc.thirdPersonVisuals);

                        GameObject opInst = UnityEngine.Object.Instantiate(opPrefab, contents.transform);
                        opInst.name = "ThirdPersonVisuals";
                        opInst.transform.localPosition = Vector3.zero;
                        opInst.transform.localRotation = Quaternion.identity;
                        opInst.transform.localScale = Vector3.one;

                        TacticalCharacterAnimator ca = opInst.GetComponent<TacticalCharacterAnimator>();
                        npc.thirdPersonVisuals = opInst;
                        npc.characterAnimator = ca;
                        if (ca != null && ca.muzzlePoint != null)
                        {
                            npc.remoteMuzzlePoint = ca.muzzlePoint;
                            if (npc.weaponController != null)
                                npc.weaponController.worldMuzzleFallback = ca.muzzlePoint;
                        }
                    }
                    PrefabUtility.SaveAsPrefabAsset(contents, netPrefabPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }
        }

        // =========================================================================
        // 1024px REALISTIC MULTICAM-BLACK + CLOTH FOLD PBR MATERIALS
        // =========================================================================
        private static CharPalette CreateCharacterPalette()
        {
            const int S = 1024;
            Texture2D camoA   = EnsureMulticamBlackAlbedo("Tex_Op_CamoV2_A.png", S);
            Texture2D clothN  = EnsureClothFoldNormal("Tex_Op_ClothFold_N.png", S);
            Texture2D cordN   = EnsureCorduraNormal("Tex_Op_Cordura_N.png", S);
            Texture2D armorN  = EnsureGrainNormal("Tex_Op_ArmorV2_N.png", S);

            return new CharPalette
            {
                UniformRipstop = MakeMat("Mat_Op_UniformRipstop", new Color(0.84f, 0.86f, 0.84f), camoA, clothN, 0.04f, 0.22f, 0.85f),
                VestCordura    = MakeMat("Mat_Op_VestCordura",    new Color(0.24f, 0.26f, 0.21f), null,  cordN,  0.06f, 0.26f, 0.85f),
                HelmetMatte    = MakeMat("Mat_Op_HelmetMatte",    new Color(0.18f, 0.20f, 0.17f), null,  armorN, 0.16f, 0.36f, 0.40f),
                ArmorPolymer   = MakeMat("Mat_Op_ArmorPolymer",   new Color(0.10f, 0.11f, 0.125f),null,  armorN, 0.18f, 0.38f, 0.42f),
                LeatherDark    = MakeMat("Mat_Op_LeatherDark",    new Color(0.085f, 0.082f, 0.080f),null,armorN, 0.12f, 0.42f, 0.45f),
                BalaclavaDark  = MakeMat("Mat_Op_BalaclavaDark",  new Color(0.085f, 0.090f, 0.100f),null,clothN, 0.04f, 0.18f, 0.55f),
                MetalHardware  = MakeMat("Mat_Op_MetalHardware",  new Color(0.28f, 0.30f, 0.34f), null,  armorN, 0.88f, 0.66f, 0.22f),
                VisorAmber     = MakeMat("Mat_Op_VisorAmber",     new Color(0.86f, 0.46f, 0.08f), null,  null,   0.94f, 0.97f, 0.00f, new Color(0.30f, 0.15f, 0.02f)),
                NvgLens        = MakeMat("Mat_Op_NvgLens",        new Color(0.04f, 0.36f, 0.44f), null,  null,   0.95f, 0.98f, 0.00f, new Color(0.03f, 0.28f, 0.34f)),
                DarkRecess     = MakeMat("Mat_Op_DarkRecess",     new Color(0.025f, 0.025f, 0.03f),null, null,   0.10f, 0.14f, 0.00f)
            };
        }

        private static Material MakeMat(string name, Color col, Texture2D mainTex, Texture2D bump, float metal, float smooth, float bumpScale, Color? emis = null)
        {
            string path = $"{MatRoot}/{name}.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find("Standard");
            m.SetColor("_Color", col);
            m.SetTexture("_MainTex", mainTex);
            m.SetFloat("_Metallic", metal);
            m.SetFloat("_Glossiness", smooth);
            if (bump != null) { m.SetTexture("_BumpMap", bump); m.SetFloat("_BumpScale", bumpScale); m.EnableKeyword("_NORMALMAP"); }
            else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
            if (emis.HasValue) { m.SetColor("_EmissionColor", emis.Value); m.EnableKeyword("_EMISSION"); }
            else m.DisableKeyword("_EMISSION");
            EditorUtility.SetDirty(m);
            return m;
        }

        private static Texture2D EnsureMulticamBlackAlbedo(string fileName, int size)
        {
            string assetPath = $"{TexRoot}/{fileName}";
            string fullPath = Path.GetFullPath(assetPath);
            if (!File.Exists(fullPath))
            {
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGB24, false);
                Color[] px = new Color[size * size];
                // Subtle realistic Shadow Company / Multicam-Black organic gradient camo
                Color cDark  = new Color(0.10f, 0.11f, 0.12f);
                Color cSlate = new Color(0.16f, 0.18f, 0.17f);
                Color cOlive = new Color(0.21f, 0.24f, 0.19f);
                Color cSand  = new Color(0.26f, 0.25f, 0.21f);
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        // Domain-warped organic camo blobs (no noisy speckles!)
                        float wx = x + Mathf.PerlinNoise(x * 0.004f, y * 0.004f) * 95f;
                        float wy = y + Mathf.PerlinNoise(x * 0.004f + 31f, y * 0.004f + 17f) * 95f;
                        float macro = Mathf.PerlinNoise(wx * 0.0055f, wy * 0.0055f);
                        float mid   = Mathf.PerlinNoise(wx * 0.011f + 9f, wy * 0.011f + 4f);
                        Color baseC = Color.Lerp(cDark, cSlate, Mathf.SmoothStep(0.32f, 0.56f, macro));
                        baseC = Color.Lerp(baseC, cOlive, Mathf.SmoothStep(0.55f, 0.72f, mid) * 0.85f);
                        if (macro > 0.68f && mid > 0.58f) baseC = Color.Lerp(baseC, cSand, 0.65f);
                        // Fine ripstop weave
                        bool grid = (x % 10 == 0) || (y % 10 == 0);
                        float weave = grid ? 0.018f : 0f;
                        px[y * size + x] = new Color(
                            Mathf.Clamp01(baseC.r + weave),
                            Mathf.Clamp01(baseC.g + weave),
                            Mathf.Clamp01(baseC.b + weave), 1f);
                    }
                }
                tex.SetPixels(px); tex.Apply();
                File.WriteAllBytes(fullPath, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static Texture2D EnsureClothFoldNormal(string fileName, int size)
        {
            string assetPath = $"{TexRoot}/{fileName}";
            string fullPath = Path.GetFullPath(assetPath);
            if (!File.Exists(fullPath))
            {
                float[] h = new float[size * size];
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        // Natural horizontal & diagonal tactical sleeve/pant fabric creases + micro-ripstop
                        float fold = Mathf.PerlinNoise(x * 0.006f, y * 0.028f) * 0.65f
                                   + Mathf.PerlinNoise(x * 0.016f + 7f, y * 0.048f + 3f) * 0.25f;
                        float rip = ((x % 10 == 0) || (y % 10 == 0)) ? 0.08f : 0f;
                        h[y * size + x] = fold + rip;
                    }
                }
                WriteNormalFromHeight(h, size, assetPath, fullPath, 1.35f);
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static Texture2D EnsureCorduraNormal(string fileName, int size)
        {
            string assetPath = $"{TexRoot}/{fileName}";
            string fullPath = Path.GetFullPath(assetPath);
            if (!File.Exists(fullPath))
            {
                float[] h = new float[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        h[y * size + x] = Mathf.Sin(x * 0.9f) * Mathf.Sin(y * 0.9f) * 0.25f + Mathf.PerlinNoise(x * 0.05f, y * 0.05f) * 0.45f;
                WriteNormalFromHeight(h, size, assetPath, fullPath, 0.95f);
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static Texture2D EnsureGrainNormal(string fileName, int size)
        {
            string assetPath = $"{TexRoot}/{fileName}";
            string fullPath = Path.GetFullPath(assetPath);
            if (!File.Exists(fullPath))
            {
                float[] h = new float[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        h[y * size + x] = Mathf.PerlinNoise(x * 0.22f, y * 0.22f) * 0.6f + Mathf.PerlinNoise(x * 0.52f, y * 0.52f) * 0.4f;
                WriteNormalFromHeight(h, size, assetPath, fullPath, 0.65f);
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static void WriteNormalFromHeight(float[] h, int size, string assetPath, string fullPath, float strength)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGB24, false);
            Color[] px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                int ym = (y - 1 + size) % size, yp = (y + 1) % size;
                for (int x = 0; x < size; x++)
                {
                    int xm = (x - 1 + size) % size, xp = (x + 1) % size;
                    float dx = (h[y * size + xp] - h[y * size + xm]) * strength;
                    float dy = (h[yp * size + x] - h[ym * size + x]) * strength;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    px[y * size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }
            tex.SetPixels(px); tex.Apply();
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (ti != null) { ti.textureType = TextureImporterType.NormalMap; ti.wrapMode = TextureWrapMode.Repeat; ti.SaveAndReimport(); }
        }

        // =========================================================================
        // 3-POSE STUDIO CHARACTER PREVIEW RENDERER (With Studio HDRI Reflections!)
        // =========================================================================
        private static void RenderCharacterShowcaseSheet(GameObject opPrefab, string outPngPath)
        {
            const int W = 1920, H = 1080;
            const int PanelW = W / 3;

            GameObject rig = new GameObject("__TempCharStudioRig__");
            rig.transform.position = new Vector3(0f, -650f, 0f);

            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.SetParent(rig.transform, false);
            floor.transform.localPosition = Vector3.zero;
            floor.transform.localScale = new Vector3(24f, 1f, 24f);
            Material floorMat = new Material(Shader.Find("Standard"));
            floorMat.SetColor("_Color", new Color(0.065f, 0.075f, 0.095f));
            floorMat.SetFloat("_Metallic", 0.20f);
            floorMat.SetFloat("_Glossiness", 0.30f);
            floor.GetComponent<MeshRenderer>().sharedMaterial = floorMat;

            Vector3 center = rig.transform.position + new Vector3(0f, 0.92f, 0f);
            CreateLight(rig.transform, "Key",  new Vector3( 2.2f, 3.2f,  2.4f), center, new Color(1.00f, 0.96f, 0.90f), 1.50f, true);
            CreateLight(rig.transform, "Fill", new Vector3(-2.4f, 1.8f,  1.6f), center, new Color(0.76f, 0.86f, 1.00f), 1.00f, false);
            CreateLight(rig.transform, "Rim",  new Vector3( 0.4f, 2.2f, -2.8f), center, new Color(0.84f, 0.94f, 1.00f), 1.55f, false);

            GameObject camGo = new GameObject("CharStudioCam");
            camGo.transform.SetParent(rig.transform, false);
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.fieldOfView = 26f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 40f;
            cam.allowMSAA = true;
            cam.allowHDR = true;

            Color prevAmb = RenderSettings.ambientLight;
            UnityEngine.Rendering.AmbientMode prevAmbMode = RenderSettings.ambientMode;
            bool prevFog = RenderSettings.fog;
            FogMode prevFogMode = RenderSettings.fogMode;
            Color prevFogColor = RenderSettings.fogColor;
            float prevFogS = RenderSettings.fogStartDistance, prevFogE = RenderSettings.fogEndDistance;

            Color bg = new Color(0.068f, 0.080f, 0.105f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.24f, 0.27f, 0.33f, 1f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = bg;
            RenderSettings.fogStartDistance = 4.5f;
            RenderSettings.fogEndDistance = 12f;

            WeaponData wM4  = AssetDatabase.LoadAssetAtPath<WeaponData>("Assets/Data/Weapons/AR_M4A1.asset");
            WeaponData wEbr = AssetDatabase.LoadAssetAtPath<WeaponData>("Assets/Data/Weapons/DMR_MK14.asset");
            WeaponData wAx  = AssetDatabase.LoadAssetAtPath<WeaponData>("Assets/Data/Weapons/SR_AX50.asset");

            Texture2D p1 = RenderOperatorPose(opPrefab, rig.transform, cam, wEbr, PanelW, H, bg,
                new Vector3(1.85f, 1.24f, 3.85f), new Vector3(0f, 0.94f, 0f),
                poseFn: (a) =>
                {
                    a.hips.localPosition = new Vector3(0f, 0.94f, 0f);
                    a.spineLower.localRotation = Quaternion.Euler(3f, 10f, 0f);
                    a.chest.localRotation = Quaternion.Euler(2f, -10f, 0f);
                    a.hipL.localRotation = Quaternion.Euler(-12f, 0f, -4f); a.kneeL.localRotation = Quaternion.Euler(14f, 0f, 0f); a.footL.localRotation = Quaternion.Euler(-2f, 0f, 0f);
                    a.hipR.localRotation = Quaternion.Euler(10f, 0f, 5f);   a.kneeR.localRotation = Quaternion.Euler(12f, 0f, 0f); a.footR.localRotation = Quaternion.Euler(-18f, 0f, 0f);
                    a.shoulderR.localRotation = Quaternion.Euler(-44f, -14f, 10f); a.elbowR.localRotation = Quaternion.Euler(-58f, 0f, 0f);
                    a.shoulderL.localRotation = Quaternion.Euler(-54f, 34f, -14f); a.elbowL.localRotation = Quaternion.Euler(-52f, 0f, 0f);
                    a.weaponSocket.localRotation = Quaternion.identity;
                });

            Texture2D p2 = RenderOperatorPose(opPrefab, rig.transform, cam, wM4, PanelW, H, bg,
                new Vector3(3.15f, 1.22f, 2.65f), new Vector3(0f, 0.94f, 0f),
                poseFn: (a) =>
                {
                    a.hips.localPosition = new Vector3(0f, 0.90f, 0f);
                    a.hips.localRotation = Quaternion.Euler(12f, -6f, 0f);
                    a.spineLower.localRotation = Quaternion.Euler(10f, 6f, 0f);
                    a.chest.localRotation = Quaternion.Euler(6f, 10f, 0f);
                    a.head.localRotation = Quaternion.Euler(-14f, -4f, 0f);
                    a.hipL.localRotation = Quaternion.Euler(-44f, 0f, 0f); a.kneeL.localRotation = Quaternion.Euler(52f, 0f, 0f); a.footL.localRotation = Quaternion.Euler(-8f, 0f, 0f);
                    a.hipR.localRotation = Quaternion.Euler(34f, 0f, 0f);  a.kneeR.localRotation = Quaternion.Euler(26f, 0f, 0f); a.footR.localRotation = Quaternion.Euler(-24f, 0f, 0f);
                    a.shoulderR.localRotation = Quaternion.Euler(-34f, -26f, 16f); a.elbowR.localRotation = Quaternion.Euler(-72f, 0f, 0f);
                    a.shoulderL.localRotation = Quaternion.Euler(-42f, 46f, -14f); a.elbowL.localRotation = Quaternion.Euler(-62f, 0f, 0f);
                    a.weaponSocket.localRotation = Quaternion.Euler(-14f, -28f, 12f);
                });

            Texture2D p3 = RenderOperatorPose(opPrefab, rig.transform, cam, wAx, PanelW, H, bg,
                new Vector3(2.85f, 1.05f, 2.95f), new Vector3(0f, 0.78f, 0f),
                poseFn: (a) =>
                {
                    a.hips.localPosition = new Vector3(0f, 0.72f, 0f);
                    a.hips.localRotation = Quaternion.Euler(12f, 0f, 0f);
                    a.spineLower.localRotation = Quaternion.Euler(10f, 12f, 0f);
                    a.chest.localRotation = Quaternion.Euler(4f, -12f, 0f);
                    a.head.localRotation = Quaternion.Euler(-14f, 0f, 0f);
                    a.hipL.localRotation = Quaternion.Euler(-56f, 0f, -6f); a.kneeL.localRotation = Quaternion.Euler(70f, 0f, 0f); a.footL.localRotation = Quaternion.Euler(-14f, 0f, 0f);
                    a.hipR.localRotation = Quaternion.Euler(-14f, 0f, 6f);  a.kneeR.localRotation = Quaternion.Euler(84f, 0f, 0f); a.footR.localRotation = Quaternion.Euler(-52f, 0f, 0f);
                    a.shoulderR.localRotation = Quaternion.Euler(-46f, -14f, 10f); a.elbowR.localRotation = Quaternion.Euler(-58f, 0f, 0f);
                    a.shoulderL.localRotation = Quaternion.Euler(-56f, 34f, -14f); a.elbowL.localRotation = Quaternion.Euler(-50f, 0f, 0f);
                    a.weaponSocket.localRotation = Quaternion.identity;
                });

            RenderSettings.ambientMode = prevAmbMode; RenderSettings.ambientLight = prevAmb;
            RenderSettings.fog = prevFog; RenderSettings.fogMode = prevFogMode; RenderSettings.fogColor = prevFogColor;
            RenderSettings.fogStartDistance = prevFogS; RenderSettings.fogEndDistance = prevFogE;

            Texture2D sheet = new Texture2D(W, H, TextureFormat.RGB24, false);
            Color[] finalPx = new Color[W * H];
            Color[] c1 = p1.GetPixels(), c2 = p2.GetPixels(), c3 = p3.GetPixels();
            for (int y = 0; y < H; y++)
            {
                Array.Copy(c1, y * PanelW, finalPx, y * W, PanelW);
                Array.Copy(c2, y * PanelW, finalPx, y * W + PanelW, PanelW);
                Array.Copy(c3, y * PanelW, finalPx, y * W + PanelW * 2, PanelW);
            }
            Color div = new Color(0.20f, 0.25f, 0.33f, 1f);
            for (int y = 0; y < H; y++)
                for (int t = -1; t <= 1; t++)
                {
                    finalPx[y * W + PanelW + t] = div;
                    finalPx[y * W + PanelW * 2 + t] = div;
                }
            sheet.SetPixels(finalPx); sheet.Apply();
            File.WriteAllBytes(outPngPath, sheet.EncodeToPNG());

            UnityEngine.Object.DestroyImmediate(floorMat);
            UnityEngine.Object.DestroyImmediate(p1);
            UnityEngine.Object.DestroyImmediate(p2);
            UnityEngine.Object.DestroyImmediate(p3);
            UnityEngine.Object.DestroyImmediate(sheet);
            UnityEngine.Object.DestroyImmediate(rig);
        }

        private static Texture2D RenderOperatorPose(GameObject opPrefab, Transform rig, Camera cam, WeaponData weapon, int w, int h, Color bg, Vector3 camLocalPos, Vector3 lookLocal, Action<TacticalCharacterAnimator> poseFn)
        {
            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(opPrefab, rig);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            TacticalCharacterAnimator anim = inst.GetComponent<TacticalCharacterAnimator>();
            anim.AutoBindBones();
            if (weapon != null) anim.SetEquippedWeapon(weapon);
            poseFn(anim);

            cam.backgroundColor = bg;
            cam.transform.position = rig.position + camLocalPos;
            cam.transform.LookAt(rig.position + lookLocal, Vector3.up);

            RenderTexture rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
            RenderTexture prev = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;

            Texture2D tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();

            cam.targetTexture = null;
            RenderTexture.active = prev;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(inst);
            return tex;
        }

        private static void CreateLight(Transform parent, string name, Vector3 localPos, Vector3 target, Color col, float intensity, bool shadows)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.LookAt(target, Vector3.up);
            Light l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = col;
            l.intensity = intensity;
            if (shadows) { l.shadows = LightShadows.Soft; l.shadowStrength = 0.7f; l.shadowBias = 0.005f; l.shadowNormalBias = 0.06f; }
            else l.shadows = LightShadows.None;
        }
    }
}
