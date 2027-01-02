using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace AugmentedFPS.EditorTools
{
    /// <summary>
    /// High-realism procedural 3D firearm generator & studio PBR renderer.
    /// Builds game-ready multi-material Unity Prefabs (LMG: M249 SAW, DMR: Mk 14 EBR, SR: AI AX50 .50 BMG)
    /// featuring organic lofted grips/stocks, arched perforated heat shields, knurled scope turrets,
    /// hex machine bolts, angled-baffle .50 BMG brake, 1024px MetallicGloss/Normal PBR textures,
    /// custom Studio Softbox HDR Reflection Cubemap, and soft-shadowed studio renders.
    /// Coordinate convention: +Z = Forward (muzzle), +Y = Up (rail), +X = Right (ejection/bolt side).
    /// </summary>
    public static class RealWeaponModelGenerator
    {
        private const string TexRoot = "Assets/Art/Weapons/GeneratedTextures";
        private const string MatRoot = "Assets/Art/Weapons/GeneratedMaterials";
        private const string LmgDir = "Assets/Art/Weapons/LMG";
        private const string DmrDir = "Assets/Art/Weapons/DMR";
        private const string SrDir = "Assets/Art/Weapons/SR";

        private class MaterialPalette
        {
            public Material ParkerizedSteel;
            public Material BluedSteel;
            public Material TitaniumChassis;
            public Material FdeCerakote;
            public Material TacticalPolymer;
            public Material GripCheckered;
            public Material OdGreenPolymer;
            public Material BrassCase;
            public Material CopperJacket;
            public Material ChromeRod;
            public Material ScopeLens;
            public Material DarkRecess;
            public Material CarbonFouled;
            public Material WhiteMarking;
        }

        private struct LoftSection
        {
            public Vector3 Center;
            public float Rx;
            public float Ry;
            public float PitchDeg; // tilt around X
            public float Power;    // 2.0 = smooth ellipse, >2 = squircle/rounded rect
            public LoftSection(Vector3 center, float rx, float ry, float pitchDeg = 0f, float power = 2.2f)
            {
                Center = center; Rx = rx; Ry = ry; PitchDeg = pitchDeg; Power = power;
            }
        }

        // =========================================================================
        // HIGH-DETAIL MULTI-SUBMESH PROCEDURAL MESH BUILDER
        // =========================================================================
        private class MultiMeshBuilder
        {
            private readonly List<Vector3> verts = new List<Vector3>(16384);
            private readonly List<Vector3> norms = new List<Vector3>(16384);
            private readonly List<Vector2> uvs = new List<Vector2>(16384);
            private readonly List<Material> materials = new List<Material>();
            private readonly List<List<int>> submeshTris = new List<List<int>>();

            private int GetSub(Material mat)
            {
                for (int i = 0; i < materials.Count; i++)
                    if (materials[i] == mat) return i;
                materials.Add(mat);
                submeshTris.Add(new List<int>(4096));
                return materials.Count - 1;
            }

            public void AddTri(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector2 uva, Vector2 uvb, Vector2 uvc)
            {
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                norms.Add(na); norms.Add(nb); norms.Add(nc);
                uvs.Add(uva); uvs.Add(uvb); uvs.Add(uvc);
                submeshTris[sub].Add(i);
                submeshTris[sub].Add(i + 1);
                submeshTris[sub].Add(i + 2);
            }

            public void AddQuadFlat(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, float uvScale = 3.2f)
            {
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                if (n.sqrMagnitude < 1e-6f) return;
                Vector3 uAxis, vAxis;
                if (Mathf.Abs(n.y) > 0.75f) { uAxis = Vector3.forward; vAxis = Vector3.right; }
                else if (Mathf.Abs(n.z) > 0.75f) { uAxis = Vector3.right; vAxis = Vector3.up; }
                else { uAxis = Vector3.forward; vAxis = Vector3.up; }
                Vector2 ua = new Vector2(Vector3.Dot(a, uAxis), Vector3.Dot(a, vAxis)) * uvScale;
                Vector2 ub = new Vector2(Vector3.Dot(b, uAxis), Vector3.Dot(b, vAxis)) * uvScale;
                Vector2 uc = new Vector2(Vector3.Dot(c, uAxis), Vector3.Dot(c, vAxis)) * uvScale;
                Vector2 ud = new Vector2(Vector3.Dot(d, uAxis), Vector3.Dot(d, vAxis)) * uvScale;
                AddTri(sub, a, b, c, n, n, n, ua, ub, uc);
                AddTri(sub, a, c, d, n, n, n, ua, uc, ud);
            }

            public void AddTriFlat(int sub, Vector3 a, Vector3 b, Vector3 c, float uvScale = 3.2f)
            {
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                if (n.sqrMagnitude < 1e-6f) return;
                Vector3 uAxis, vAxis;
                if (Mathf.Abs(n.y) > 0.75f) { uAxis = Vector3.forward; vAxis = Vector3.right; }
                else if (Mathf.Abs(n.z) > 0.75f) { uAxis = Vector3.right; vAxis = Vector3.up; }
                else { uAxis = Vector3.forward; vAxis = Vector3.up; }
                Vector2 ua = new Vector2(Vector3.Dot(a, uAxis), Vector3.Dot(a, vAxis)) * uvScale;
                Vector2 ub = new Vector2(Vector3.Dot(b, uAxis), Vector3.Dot(b, vAxis)) * uvScale;
                Vector2 uc = new Vector2(Vector3.Dot(c, uAxis), Vector3.Dot(c, vAxis)) * uvScale;
                AddTri(sub, a, b, c, n, n, n, ua, ub, uc);
            }

            public void AddBox(Material mat, Vector3 center, Vector3 size, Quaternion rot)
            {
                int sub = GetSub(mat);
                Vector3 h = size * 0.5f;
                Vector3[] c =
                {
                    new Vector3(-h.x, -h.y, -h.z), new Vector3( h.x, -h.y, -h.z),
                    new Vector3( h.x,  h.y, -h.z), new Vector3(-h.x,  h.y, -h.z),
                    new Vector3(-h.x, -h.y,  h.z), new Vector3( h.x, -h.y,  h.z),
                    new Vector3( h.x,  h.y,  h.z), new Vector3(-h.x,  h.y,  h.z)
                };
                for (int i = 0; i < 8; i++) c[i] = center + rot * c[i];
                AddQuadFlat(sub, c[0], c[3], c[2], c[1]);
                AddQuadFlat(sub, c[5], c[6], c[7], c[4]);
                AddQuadFlat(sub, c[4], c[7], c[3], c[0]);
                AddQuadFlat(sub, c[1], c[2], c[6], c[5]);
                AddQuadFlat(sub, c[3], c[7], c[6], c[2]);
                AddQuadFlat(sub, c[4], c[0], c[1], c[5]);
            }

            public void AddBox(Material mat, Vector3 center, Vector3 size) => AddBox(mat, center, size, Quaternion.identity);

            public void AddChamferedBox(Material mat, Vector3 center, Vector3 size, float bevel, Quaternion rot)
            {
                float b = Mathf.Min(bevel, Mathf.Min(size.x, Mathf.Min(size.y, size.z)) * 0.42f);
                if (b <= 0.0002f) { AddBox(mat, center, size, rot); return; }

                int sub = GetSub(mat);
                Vector3 h = size * 0.5f;
                Vector3 ih = h - new Vector3(b, b, b);
                Vector3 P(float x, float y, float z) => center + rot * new Vector3(x, y, z);

                Vector3 ty0 = P(-ih.x, h.y, -ih.z), ty1 = P(-ih.x, h.y, ih.z), ty2 = P(ih.x, h.y, ih.z), ty3 = P(ih.x, h.y, -ih.z);
                AddQuadFlat(sub, ty0, ty1, ty2, ty3);
                Vector3 by0 = P(-ih.x, -h.y, ih.z), by1 = P(-ih.x, -h.y, -ih.z), by2 = P(ih.x, -h.y, -ih.z), by3 = P(ih.x, -h.y, ih.z);
                AddQuadFlat(sub, by0, by1, by2, by3);
                Vector3 rx0 = P(h.x, -ih.y, -ih.z), rx1 = P(h.x, ih.y, -ih.z), rx2 = P(h.x, ih.y, ih.z), rx3 = P(h.x, -ih.y, ih.z);
                AddQuadFlat(sub, rx0, rx1, rx2, rx3);
                Vector3 lx0 = P(-h.x, -ih.y, ih.z), lx1 = P(-h.x, ih.y, ih.z), lx2 = P(-h.x, ih.y, -ih.z), lx3 = P(-h.x, -ih.y, -ih.z);
                AddQuadFlat(sub, lx0, lx1, lx2, lx3);
                Vector3 fz0 = P(ih.x, -ih.y, h.z), fz1 = P(ih.x, ih.y, h.z), fz2 = P(-ih.x, ih.y, h.z), fz3 = P(-ih.x, -ih.y, h.z);
                AddQuadFlat(sub, fz0, fz1, fz2, fz3);
                Vector3 bz0 = P(-ih.x, -ih.y, -h.z), bz1 = P(-ih.x, ih.y, -h.z), bz2 = P(ih.x, ih.y, -h.z), bz3 = P(ih.x, -ih.y, -h.z);
                AddQuadFlat(sub, bz0, bz1, bz2, bz3);

                AddQuadFlat(sub, ty3, ty2, rx2, rx1);
                AddQuadFlat(sub, lx2, lx1, ty1, ty0);
                AddQuadFlat(sub, ty1, fz2, fz1, ty2);
                AddQuadFlat(sub, bz1, ty0, ty3, bz2);

                AddQuadFlat(sub, rx0, rx3, by3, by2);
                AddQuadFlat(sub, by0, lx0, lx3, by1);
                AddQuadFlat(sub, fz3, by0, by3, fz0);
                AddQuadFlat(sub, by1, bz0, bz3, by2);

                AddQuadFlat(sub, rx3, rx2, fz1, fz0);
                AddQuadFlat(sub, bz3, bz2, rx1, rx0);
                AddQuadFlat(sub, fz3, fz2, lx1, lx0);
                AddQuadFlat(sub, lx3, lx2, bz1, bz0);

                AddTriFlat(sub, ty2, fz1, rx2);
                AddTriFlat(sub, ty3, rx1, bz2);
                AddTriFlat(sub, ty1, lx1, fz2);
                AddTriFlat(sub, ty0, bz1, lx2);
                AddTriFlat(sub, by3, rx3, fz0);
                AddTriFlat(sub, by2, bz3, rx0);
                AddTriFlat(sub, by0, fz3, lx0);
                AddTriFlat(sub, by1, lx3, bz0);
            }

            public void AddChamferedBox(Material mat, Vector3 center, Vector3 size, float bevel)
                => AddChamferedBox(mat, center, size, bevel, Quaternion.identity);

            /// <summary>
            /// Smooth organic loft through superellipse cross-sections (ideal for real ergonomic pistol grips,
            /// contoured palm swells, curved cheek risers, tapered ammo pouches, and sculpted sniper stocks!).
            /// </summary>
            public void AddRoundedLoft(Material mat, LoftSection[] sections, int radialSegs = 34, bool capStart = true, bool capEnd = true)
            {
                int sub = GetSub(mat);
                int rings = sections.Length;
                if (rings < 2) return;

                Vector3[,] pos = new Vector3[rings, radialSegs];
                Vector3[,] nrm = new Vector3[rings, radialSegs];

                for (int r = 0; r < rings; r++)
                {
                    LoftSection sec = sections[r];
                    Quaternion q = Quaternion.Euler(sec.PitchDeg, 0f, 0f);
                    float exp = 2f / Mathf.Max(1.2f, sec.Power);

                    for (int s = 0; s < radialSegs; s++)
                    {
                        float a = (s / (float)radialSegs) * Mathf.PI * 2f;
                        float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                        float lx = Mathf.Sign(ca) * Mathf.Pow(Mathf.Abs(ca), exp) * sec.Rx;
                        float lz = Mathf.Sign(sa) * Mathf.Pow(Mathf.Abs(sa), exp) * sec.Ry;
                        pos[r, s] = sec.Center + q * new Vector3(lx, 0f, lz);
                    }
                }

                // Compute smooth averaged vertex normals across the loft surface
                for (int r = 0; r < rings; r++)
                {
                    for (int s = 0; s < radialSegs; s++)
                    {
                        int sPrev = (s - 1 + radialSegs) % radialSegs;
                        int sNext = (s + 1) % radialSegs;
                        Vector3 tS = pos[r, sNext] - pos[r, sPrev];
                        Vector3 tR;
                        if (r == 0) tR = pos[1, s] - pos[0, s];
                        else if (r == rings - 1) tR = pos[rings - 1, s] - pos[rings - 2, s];
                        else tR = pos[r + 1, s] - pos[r - 1, s];
                        Vector3 n = Vector3.Cross(tS, tR).normalized;
                        // Ensure outward normal pointing away from section center
                        if (Vector3.Dot(n, pos[r, s] - sections[r].Center) < 0f) n = -n;
                        nrm[r, s] = n.sqrMagnitude > 1e-5f ? n : Vector3.up;
                    }
                }

                for (int r = 0; r < rings - 1; r++)
                {
                    float v0 = r / (float)(rings - 1) * 2.5f;
                    float v1 = (r + 1) / (float)(rings - 1) * 2.5f;
                    for (int s = 0; s < radialSegs; s++)
                    {
                        int sn = (s + 1) % radialSegs;
                        float u0 = s / (float)radialSegs * 2.0f;
                        float u1 = (s + 1) / (float)radialSegs * 2.0f;

                        Vector3 p00 = pos[r, s], p01 = pos[r, sn], p10 = pos[r + 1, s], p11 = pos[r + 1, sn];
                        Vector3 n00 = nrm[r, s], n01 = nrm[r, sn], n10 = nrm[r + 1, s], n11 = nrm[r + 1, sn];

                        // Orient winding to match outward normal
                        Vector3 faceN = Vector3.Cross(p01 - p00, p11 - p00);
                        if (Vector3.Dot(faceN, n00 + n01 + n11) >= 0f)
                        {
                            AddTri(sub, p00, p01, p11, n00, n01, n11, new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1));
                            AddTri(sub, p00, p11, p10, n00, n11, n10, new Vector2(u0, v0), new Vector2(u1, v1), new Vector2(u0, v1));
                        }
                        else
                        {
                            AddTri(sub, p00, p11, p01, n00, n11, n01, new Vector2(u0, v0), new Vector2(u1, v1), new Vector2(u1, v0));
                            AddTri(sub, p00, p10, p11, n00, n10, n11, new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1));
                        }
                    }
                }

                if (capStart)
                {
                    Vector3 c = sections[0].Center;
                    Vector3 n = (sections[0].Center - sections[1].Center).normalized;
                    for (int s = 0; s < radialSegs; s++)
                    {
                        int sn = (s + 1) % radialSegs;
                        Vector3 fn = Vector3.Cross(pos[0, s] - c, pos[0, sn] - c);
                        if (Vector3.Dot(fn, n) >= 0f)
                            AddTri(sub, c, pos[0, s], pos[0, sn], n, n, n, Vector2.zero, Vector2.right, Vector2.up);
                        else
                            AddTri(sub, c, pos[0, sn], pos[0, s], n, n, n, Vector2.zero, Vector2.up, Vector2.right);
                    }
                }
                if (capEnd)
                {
                    int last = rings - 1;
                    Vector3 c = sections[last].Center;
                    Vector3 n = (sections[last].Center - sections[last - 1].Center).normalized;
                    for (int s = 0; s < radialSegs; s++)
                    {
                        int sn = (s + 1) % radialSegs;
                        Vector3 fn = Vector3.Cross(pos[last, s] - c, pos[last, sn] - c);
                        if (Vector3.Dot(fn, n) >= 0f)
                            AddTri(sub, c, pos[last, s], pos[last, sn], n, n, n, Vector2.zero, Vector2.right, Vector2.up);
                        else
                            AddTri(sub, c, pos[last, sn], pos[last, s], n, n, n, Vector2.zero, Vector2.up, Vector2.right);
                    }
                }
            }

            /// <summary>
            /// Smooth arched cylindrical shell (real M249 curved heat shield, EBR curved barrel shroud, Kydex cheek saddle!).
            /// </summary>
            public void AddArchedShell(Material mat, float zStart, float zEnd, float centerY, float outerR, float thickness, float startAngleDeg, float endAngleDeg, int arcSegs = 28)
            {
                int sub = GetSub(mat);
                float innerR = Mathf.Max(0.002f, outerR - thickness);

                Vector3[] o0 = new Vector3[arcSegs + 1];
                Vector3[] o1 = new Vector3[arcSegs + 1];
                Vector3[] i0 = new Vector3[arcSegs + 1];
                Vector3[] i1 = new Vector3[arcSegs + 1];
                Vector3[] nOut = new Vector3[arcSegs + 1];

                for (int k = 0; k <= arcSegs; k++)
                {
                    float t = k / (float)arcSegs;
                    float a = Mathf.Lerp(startAngleDeg, endAngleDeg, t) * Mathf.Deg2Rad;
                    float cx = Mathf.Cos(a), sy = Mathf.Sin(a);
                    nOut[k] = new Vector3(cx, sy, 0f);
                    o0[k] = new Vector3(cx * outerR, centerY + sy * outerR, zStart);
                    o1[k] = new Vector3(cx * outerR, centerY + sy * outerR, zEnd);
                    i0[k] = new Vector3(cx * innerR, centerY + sy * innerR, zStart);
                    i1[k] = new Vector3(cx * innerR, centerY + sy * innerR, zEnd);
                }

                for (int k = 0; k < arcSegs; k++)
                {
                    float u0 = k / (float)arcSegs * 2f;
                    float u1 = (k + 1) / (float)arcSegs * 2f;
                    float v0 = zStart * 4f, v1 = zEnd * 4f;

                    // Outer smooth arch
                    AddTri(sub, o0[k], o0[k + 1], o1[k + 1], nOut[k], nOut[k + 1], nOut[k + 1], new Vector2(v0, u0), new Vector2(v0, u1), new Vector2(v1, u1));
                    AddTri(sub, o0[k], o1[k + 1], o1[k], nOut[k], nOut[k + 1], nOut[k], new Vector2(v0, u0), new Vector2(v1, u1), new Vector2(v1, u0));

                    // Inner concave surface
                    AddTri(sub, i0[k], i1[k + 1], i0[k + 1], -nOut[k], -nOut[k + 1], -nOut[k + 1], new Vector2(v0, u0), new Vector2(v1, u1), new Vector2(v0, u1));
                    AddTri(sub, i0[k], i1[k], i1[k + 1], -nOut[k], -nOut[k], -nOut[k + 1], new Vector2(v0, u0), new Vector2(v1, u0), new Vector2(v1, u1));

                    // Front & Rear rim caps
                    AddQuadFlat(sub, i0[k], o0[k], o0[k + 1], i0[k + 1]);
                    AddQuadFlat(sub, o1[k], i1[k], i1[k + 1], o1[k + 1]);
                }

                // Left & right longitudinal edge caps
                AddQuadFlat(sub, i0[0], i1[0], o1[0], o0[0]);
                AddQuadFlat(sub, o0[arcSegs], o1[arcSegs], i1[arcSegs], i0[arcSegs]);
            }

            public void AddLathe(Material mat, Vector3 origin, Quaternion rot, Vector2[] profile, int radialSegs = 36, bool capStart = true, bool capEnd = true, bool hardRings = false)
            {
                int sub = GetSub(mat);
                int rings = profile.Length;
                if (rings < 2) return;

                Vector3[,] ringPos = new Vector3[rings, radialSegs];
                for (int r = 0; r < rings; r++)
                {
                    float z = profile[r].x;
                    float rad = profile[r].y;
                    for (int s = 0; s < radialSegs; s++)
                    {
                        float a = (s / (float)radialSegs) * Mathf.PI * 2f;
                        ringPos[r, s] = origin + rot * new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad, z);
                    }
                }

                for (int r = 0; r < rings - 1; r++)
                {
                    float z0 = profile[r].x, r0 = profile[r].y;
                    float z1 = profile[r + 1].x, r1 = profile[r + 1].y;
                    Vector2 slopeN = new Vector2(-(r1 - r0), z1 - z0).normalized;

                    for (int s = 0; s < radialSegs; s++)
                    {
                        int sNext = (s + 1) % radialSegs;
                        Vector3 p00 = ringPos[r, s], p01 = ringPos[r, sNext];
                        Vector3 p10 = ringPos[r + 1, s], p11 = ringPos[r + 1, sNext];

                        if (hardRings)
                        {
                            AddQuadFlat(sub, p00, p01, p11, p10);
                        }
                        else
                        {
                            float a0 = (s / (float)radialSegs) * Mathf.PI * 2f;
                            float a1 = (sNext / (float)radialSegs) * Mathf.PI * 2f;
                            Vector3 n0 = rot * new Vector3(Mathf.Cos(a0) * slopeN.y, Mathf.Sin(a0) * slopeN.y, slopeN.x).normalized;
                            Vector3 n1 = rot * new Vector3(Mathf.Cos(a1) * slopeN.y, Mathf.Sin(a1) * slopeN.y, slopeN.x).normalized;
                            float u0 = s / (float)radialSegs * 2f, u1 = (s + 1) / (float)radialSegs * 2f;
                            float v0 = z0 * 4f, v1 = z1 * 4f;
                            AddTri(sub, p00, p01, p11, n0, n1, n1, new Vector2(v0, u0), new Vector2(v0, u1), new Vector2(v1, u1));
                            AddTri(sub, p00, p11, p10, n0, n1, n0, new Vector2(v0, u0), new Vector2(v1, u1), new Vector2(v1, u0));
                        }
                    }
                }

                if (capStart && profile[0].y > 1e-5f)
                {
                    Vector3 c = origin + rot * new Vector3(0f, 0f, profile[0].x);
                    Vector3 n = rot * Vector3.back;
                    for (int s = 0; s < radialSegs; s++)
                    {
                        int sn = (s + 1) % radialSegs;
                        AddTri(sub, c, ringPos[0, sn], ringPos[0, s], n, n, n, Vector2.zero, Vector2.right, Vector2.up);
                    }
                }
                if (capEnd && profile[rings - 1].y > 1e-5f)
                {
                    Vector3 c = origin + rot * new Vector3(0f, 0f, profile[rings - 1].x);
                    Vector3 n = rot * Vector3.forward;
                    for (int s = 0; s < radialSegs; s++)
                    {
                        int sn = (s + 1) % radialSegs;
                        AddTri(sub, c, ringPos[rings - 1, s], ringPos[rings - 1, sn], n, n, n, Vector2.zero, Vector2.right, Vector2.up);
                    }
                }
            }

            /// <summary>
            /// Real 3D machined knurled tactical turret/dial (elevation/windage turrets, parallax dials, thumbwheels).
            /// </summary>
            public void AddKnurledDial(Material mat, Vector3 origin, Quaternion rot, float length, float outerR, float grooveDepth = 0.0014f, int teeth = 24)
            {
                int sub = GetSub(mat);
                int segs = teeth * 2;
                float bevel = Mathf.Min(0.002f, length * 0.16f);
                float[] zs = { 0f, bevel, length - bevel, length };
                float[] scaleR = { 0.88f, 1.0f, 1.0f, 0.88f };

                Vector3[,] grid = new Vector3[4, segs];
                for (int zi = 0; zi < 4; zi++)
                {
                    bool knurlBand = (zi == 1 || zi == 2);
                    for (int s = 0; s < segs; s++)
                    {
                        float a = (s / (float)segs) * Mathf.PI * 2f;
                        float r = outerR * scaleR[zi] - (knurlBand && (s % 2 == 1) ? grooveDepth : 0f);
                        grid[zi, s] = origin + rot * new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, zs[zi]);
                    }
                }
                for (int zi = 0; zi < 3; zi++)
                    for (int s = 0; s < segs; s++)
                        AddQuadFlat(sub, grid[zi, s], grid[zi, (s + 1) % segs], grid[zi + 1, (s + 1) % segs], grid[zi + 1, s]);

                Vector3 cEnd = origin + rot * new Vector3(0f, 0f, length);
                Vector3 nEnd = rot * Vector3.forward;
                for (int s = 0; s < segs; s++)
                    AddTri(sub, cEnd, grid[3, s], grid[3, (s + 1) % segs], nEnd, nEnd, nEnd, Vector2.zero, Vector2.right, Vector2.up);
            }

            /// <summary>
            /// Realistic Torx/Allen socket machine bolt head along chassis/scope rings/receiver.
            /// </summary>
            public void AddHexBolt(Material steel, Material recess, Vector3 pos, Vector3 outwardNormal, float r = 0.0038f, float h = 0.0022f)
            {
                Vector3 dir = outwardNormal.normalized;
                Quaternion q = Quaternion.LookRotation(dir, Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up);
                AddLathe(steel, pos, q, new[] { new Vector2(0f, r), new Vector2(h * 0.7f, r), new Vector2(h, r * 0.8f) }, 10, false, true, true);
                AddLathe(recess, pos + dir * (h * 0.96f), q, new[] { new Vector2(0f, r * 0.45f), new Vector2(0.0004f, r * 0.45f) }, 6, false, true, true);
            }

            public void AddCylinder(Material mat, Vector3 p0, Vector3 p1, float r0, float r1, int segs = 20, bool capStart = true, bool capEnd = true)
            {
                Vector3 dir = p1 - p0;
                float len = dir.magnitude;
                if (len < 1e-5f) return;
                Quaternion rot = Quaternion.LookRotation(dir / len, Mathf.Abs(Vector3.Dot(dir / len, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up);
                AddLathe(mat, p0, rot, new[] { new Vector2(0f, r0), new Vector2(len, r1) }, segs, capStart, capEnd);
            }

            public void AddFlutedBarrel(Material mat, Vector3 origin, float length, float outerR, float fluteDepth, int fluteCount = 8, int samplesPerFlute = 10)
            {
                int sub = GetSub(mat);
                int totalSegs = fluteCount * samplesPerFlute;
                int zSteps = 10;
                float leadIn = Mathf.Min(0.028f, length * 0.10f);

                Vector3[,] grid = new Vector3[zSteps + 1, totalSegs];
                for (int zi = 0; zi <= zSteps; zi++)
                {
                    float z = (zi / (float)zSteps) * length;
                    float w = 1f;
                    if (z < leadIn) w = Mathf.SmoothStep(0f, 1f, z / leadIn);
                    else if (z > length - leadIn) w = Mathf.SmoothStep(0f, 1f, (length - z) / leadIn);

                    for (int s = 0; s < totalSegs; s++)
                    {
                        float a = (s / (float)totalSegs) * Mathf.PI * 2f;
                        float lt = (s % samplesPerFlute) / (float)samplesPerFlute;
                        float groove = (lt > 0.20f && lt < 0.80f) ? Mathf.Sin(((lt - 0.20f) / 0.60f) * Mathf.PI) : 0f;
                        float rad = outerR - groove * fluteDepth * w;
                        grid[zi, s] = origin + new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad, z);
                    }
                }
                for (int zi = 0; zi < zSteps; zi++)
                    for (int s = 0; s < totalSegs; s++)
                        AddQuadFlat(sub, grid[zi, s], grid[zi, (s + 1) % totalSegs], grid[zi + 1, (s + 1) % totalSegs], grid[zi + 1, s]);
            }

            public void AddExtrudedYZ(Material mat, Vector2[] polyZY, float centerX, float widthX)
            {
                int sub = GetSub(mat);
                int n = polyZY.Length;
                if (n < 3) return;
                float hx = widthX * 0.5f;

                float area2 = 0f;
                for (int i = 0; i < n; i++)
                {
                    Vector2 a = polyZY[i], b = polyZY[(i + 1) % n];
                    area2 += (a.x * b.y - b.x * a.y);
                }
                Vector2[] pts = new Vector2[n];
                if (area2 < 0f) for (int i = 0; i < n; i++) pts[i] = polyZY[n - 1 - i];
                else Array.Copy(polyZY, pts, n);

                for (int i = 0; i < n; i++)
                {
                    Vector2 a = pts[i], b = pts[(i + 1) % n];
                    AddQuadFlat(sub,
                        new Vector3(centerX + hx, a.y, a.x), new Vector3(centerX + hx, b.y, b.x),
                        new Vector3(centerX - hx, b.y, b.x), new Vector3(centerX - hx, a.y, a.x));
                }

                List<int> idx = new List<int>(n);
                for (int i = 0; i < n; i++) idx.Add(i);
                int guard = 0;
                while (idx.Count >= 3 && guard < 1000)
                {
                    guard++;
                    bool clipped = false;
                    for (int i = 0; i < idx.Count; i++)
                    {
                        int prev = idx[(i - 1 + idx.Count) % idx.Count];
                        int curr = idx[i];
                        int next = idx[(i + 1) % idx.Count];
                        Vector2 a = pts[prev], b = pts[curr], c = pts[next];
                        if (Cross2D(b - a, c - a) <= 1e-6f) continue;

                        bool inside = false;
                        for (int j = 0; j < idx.Count; j++)
                        {
                            int k = idx[j];
                            if (k == prev || k == curr || k == next) continue;
                            if (PointInTri2D(pts[k], a, b, c)) { inside = true; break; }
                        }
                        if (inside) continue;

                        AddTriFlat(sub, new Vector3(centerX + hx, a.y, a.x), new Vector3(centerX + hx, c.y, c.x), new Vector3(centerX + hx, b.y, b.x));
                        AddTriFlat(sub, new Vector3(centerX - hx, a.y, a.x), new Vector3(centerX - hx, b.y, b.x), new Vector3(centerX - hx, c.y, c.x));
                        idx.RemoveAt(i);
                        clipped = true;
                        break;
                    }
                    if (!clipped) break;
                }
            }

            private static float Cross2D(Vector2 u, Vector2 v) => u.x * v.y - u.y * v.x;
            private static bool PointInTri2D(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
            {
                return Cross2D(b - a, p - a) >= -1e-6f && Cross2D(c - b, p - b) >= -1e-6f && Cross2D(a - c, p - c) >= -1e-6f;
            }

            public void AddPicatinnyRail(Material mat, float zStart, float zEnd, float yBase, float width = 0.021f, float height = 0.0095f, float xCenter = 0f, float rollDeg = 0f)
            {
                float len = zEnd - zStart;
                if (len <= 0.01f) return;
                float zMid = (zStart + zEnd) * 0.5f;
                Quaternion q = Quaternion.Euler(0f, 0f, rollDeg);
                Vector3 L(Vector3 local) => new Vector3(xCenter, yBase, zMid) + q * local;

                AddChamferedBox(mat, L(new Vector3(0f, height * 0.28f, 0f)), new Vector3(width * 0.70f, height * 0.56f, len), 0.0012f, q);
                float pitch = 0.0102f;
                int count = Mathf.Max(2, Mathf.FloorToInt(len / pitch));
                float lugLen = pitch * 0.54f;
                float firstZ = -len * 0.5f + pitch * 0.5f;
                for (int i = 0; i < count; i++)
                {
                    float lz = firstZ + i * pitch;
                    if (lz + lugLen * 0.5f > len * 0.5f) break;
                    AddChamferedBox(mat, L(new Vector3(0f, height * 0.76f, lz)), new Vector3(width, height * 0.44f, lugLen), 0.0012f, q);
                }
            }

            public void AddSlottedFlashHider(Material steel, Material carbon, Vector3 origin, float length, float outerR, int slots = 5)
            {
                AddLathe(steel, origin, Quaternion.identity, new[]
                {
                    new Vector2(0f, outerR * 0.86f), new Vector2(length * 0.14f, outerR * 1.02f),
                    new Vector2(length * 0.24f, outerR)
                }, 20);
                float p0 = length * 0.22f, p1 = length * 0.85f;
                for (int i = 0; i < slots; i++)
                {
                    float a = (i / (float)slots) * Mathf.PI * 2f;
                    Vector3 dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                    AddChamferedBox(steel, origin + dir * (outerR * 0.78f) + new Vector3(0f, 0f, (p0 + p1) * 0.5f),
                        new Vector3(outerR * 0.36f, outerR * 0.46f, p1 - p0), 0.0008f, Quaternion.Euler(0f, 0f, a * Mathf.Rad2Deg));
                }
                AddLathe(steel, origin, Quaternion.identity, new[]
                {
                    new Vector2(length * 0.83f, outerR), new Vector2(length * 0.96f, outerR), new Vector2(length, outerR * 0.80f)
                }, 20, false, true);
                AddCylinder(carbon, origin + new Vector3(0f, 0f, length * 0.12f), origin + new Vector3(0f, 0f, length * 1.002f), outerR * 0.54f, outerR * 0.54f, 16, false, true);
            }

            /// <summary>
            /// Authentic AI AX50 swept-angle 3-chamber baffled .50 BMG muzzle brake with carbon-fouled blast chambers!
            /// </summary>
            public void AddAngledBaffleBrake(Material steel, Material carbon, Vector3 origin, float length, float width, float height, int chambers = 3)
            {
                // Hex lock-nut + threaded collar
                AddLathe(steel, origin, Quaternion.identity, new[]
                {
                    new Vector2(-0.016f, height * 0.42f), new Vector2(-0.004f, height * 0.50f),
                    new Vector2(0.014f, height * 0.50f), new Vector2(0.020f, height * 0.46f)
                }, 12, true, false, true);

                float bStart = 0.016f, bLen = length - bStart;
                float plateT = height * 0.22f;
                // Top & bottom beveled steel armor plates
                AddChamferedBox(steel, origin + new Vector3(0f,  (height - plateT) * 0.5f, bStart + bLen * 0.5f), new Vector3(width, plateT, bLen), 0.0035f);
                AddChamferedBox(steel, origin + new Vector3(0f, -(height - plateT) * 0.5f, bStart + bLen * 0.5f), new Vector3(width, plateT, bLen), 0.0035f);

                // Rear & front vertical walls
                AddChamferedBox(steel, origin + new Vector3(0f, 0f, bStart + 0.006f), new Vector3(width * 0.96f, height * 0.94f, 0.011f), 0.002f);
                AddChamferedBox(steel, origin + new Vector3(0f, 0f, length - 0.006f), new Vector3(width * 0.96f, height * 0.94f, 0.011f), 0.002f);

                // Swept-back internal blast baffles (angled 18 deg rearward to deflect .50 BMG gas!)
                for (int i = 1; i < chambers; i++)
                {
                    float z = bStart + (i / (float)chambers) * bLen;
                    AddChamferedBox(steel, origin + new Vector3( width * 0.22f, 0f, z), new Vector3(width * 0.48f, height * 0.90f, 0.0085f), 0.0018f, Quaternion.Euler(0f,  20f, 0f));
                    AddChamferedBox(steel, origin + new Vector3(-width * 0.22f, 0f, z), new Vector3(width * 0.48f, height * 0.90f, 0.0085f), 0.0018f, Quaternion.Euler(0f, -20f, 0f));
                }

                // Carbon-darkened inner bore tube visible through ports & crown
                AddCylinder(carbon, origin + new Vector3(0f, 0f, bStart + 0.002f), origin + new Vector3(0f, 0f, length + 0.001f), height * 0.25f, height * 0.25f, 18, false, true);
            }

            public void AddSweptTube(Material mat, Vector3[] pts, float radius, int segs = 14)
            {
                for (int i = 0; i < pts.Length - 1; i++)
                    AddCylinder(mat, pts[i], pts[i + 1], radius, radius, segs, i == 0, i == pts.Length - 2);
            }

            public Mesh BuildMesh(string name, out Material[] outMaterials, float smoothCreaseAngleDeg = 48f)
            {
                // Weld & blend normals across shared vertices within smoothCreaseAngleDeg so 45° CNC chamfers
                // and fluted barrels shade like silky-smooth rounded high-poly fillets while 90° Picatinny edges stay razor crisp!
                int vc = verts.Count;
                Vector3[] weldedNorms = new Vector3[vc];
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

                float cosThresh = Mathf.Cos(smoothCreaseAngleDeg * Mathf.Deg2Rad);
                for (int i = 0; i < vc; i++)
                {
                    Vector3 baseN = norms[i];
                    Vector3 accum = baseN;
                    List<int> bucket = posBuckets[QuantizePos(verts[i])];
                    for (int b = 0; b < bucket.Count; b++)
                    {
                        int o = bucket[b];
                        if (o == i) continue;
                        if (Vector3.Dot(baseN, norms[o]) >= cosThresh)
                            accum += norms[o];
                    }
                    weldedNorms[i] = accum.sqrMagnitude > 1e-8f ? accum.normalized : baseN;
                }

                Mesh mesh = new Mesh { name = name };
                if (vc > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(verts);
                mesh.SetNormals(weldedNorms);
                mesh.SetUVs(0, uvs);
                mesh.subMeshCount = submeshTris.Count;
                for (int i = 0; i < submeshTris.Count; i++) mesh.SetTriangles(submeshTris[i], i);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                outMaterials = materials.ToArray();
                return mesh;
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
        // MENU ENTRY POINT
        // =========================================================================
        [MenuItem("AugmentedFPS/Art/Generate LMG, DMR, SR 3D Models & Render Previews")]
        public static void GenerateAllAndRenderPreviews()
        {
            Directory.CreateDirectory(TexRoot);
            Directory.CreateDirectory(MatRoot);
            Directory.CreateDirectory(LmgDir);
            Directory.CreateDirectory(DmrDir);
            Directory.CreateDirectory(SrDir);

            MaterialPalette pal = CreateOrLoadPalette();

            BuildAndSaveM249(pal);
            BuildAndSaveMk14Ebr(pal);
            BuildAndSaveAx50(pal);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            GameObject lmgPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{LmgDir}/LMG_M249_SAW.prefab");
            GameObject dmrPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{DmrDir}/DMR_MK14_EBR.prefab");
            GameObject srPrefab  = AssetDatabase.LoadAssetAtPath<GameObject>($"{SrDir}/SR_AX50.prefab");

            string artifactDir = @"C:\Users\hss19\.gemini\antigravity\brain\afccedbd-9db4-4d6e-82fa-ed5548267299";
            if (!Directory.Exists(artifactDir))
                artifactDir = Path.Combine(Application.dataPath, "..", "WeaponPreviews");
            Directory.CreateDirectory(artifactDir);

            Cubemap studioEnv = BuildStudioSoftboxCubemap();

            RenderWeaponSheet(lmgPrefab, studioEnv, Path.Combine(artifactDir, "preview_LMG_M249.png"), 0.72f, flipHeroLeft: true);
            RenderWeaponSheet(dmrPrefab, studioEnv, Path.Combine(artifactDir, "preview_DMR_MK14.png"), 0.72f, flipHeroLeft: false);
            RenderWeaponSheet(srPrefab,  studioEnv, Path.Combine(artifactDir, "preview_SR_AX50.png"),  0.80f, flipHeroLeft: false);

            UnityEngine.Object.DestroyImmediate(studioEnv);
            Debug.Log("[RealWeaponModelGenerator] Generated high-realism 3D Prefabs & Studio HDRI preview PNGs!");
        }

        // =========================================================================
        // 1. LMG — FN M249 SAW (Para) — High-Realism Edition
        // =========================================================================
        private static GameObject BuildAndSaveM249(MaterialPalette p)
        {
            MultiMeshBuilder body = new MultiMeshBuilder();
            MultiMeshBuilder irons = new MultiMeshBuilder();

            // --- Stamped Steel Receiver with stepped side stiffeners, dust cover, rivets & bolts ---
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(0f, 0.022f, 0.025f), new Vector3(0.066f, 0.084f, 0.318f), 0.006f);
            // Stepped lower trigger receiver rail & beveled side stamping channels
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, -0.024f, 0.015f), new Vector3(0.054f, 0.022f, 0.275f), 0.004f);
            body.AddChamferedBox(p.BluedSteel, new Vector3( 0.034f, 0.022f, 0.018f), new Vector3(0.005f, 0.012f, 0.260f), 0.0015f);
            body.AddChamferedBox(p.BluedSteel, new Vector3(-0.034f, 0.022f, -0.040f), new Vector3(0.005f, 0.012f, 0.145f), 0.0015f);

            // Right-side ejection port with spring-loaded hinged dust cover + charging track
            body.AddBox(p.DarkRecess, new Vector3(0.0335f, 0.012f, 0.048f), new Vector3(0.004f, 0.022f, 0.072f));
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(0.037f, -0.004f, 0.048f), new Vector3(0.004f, 0.016f, 0.070f), 0.001f, Quaternion.Euler(0f, 0f, -22f));
            body.AddBox(p.DarkRecess, new Vector3(0.0345f, 0.034f, 0.055f), new Vector3(0.004f, 0.008f, 0.155f));
            // Non-reciprocating charging handle + contoured grip knob
            body.AddCylinder(p.BluedSteel, new Vector3(0.032f, 0.034f, 0.095f), new Vector3(0.060f, 0.034f, 0.092f), 0.005f, 0.0058f, 14);
            body.AddLathe(p.GripCheckered, new Vector3(0.058f, 0.034f, 0.092f), Quaternion.Euler(0f, 92f, 0f), new[]
            {
                new Vector2(0.000f, 0.007f), new Vector2(0.005f, 0.0105f), new Vector2(0.016f, 0.010f), new Vector2(0.022f, 0.0065f)
            }, 16);

            // Receiver cross-pins & hex mounting bolts on both sides
            float[] pinZs = { -0.112f, -0.052f, 0.012f, 0.122f, 0.158f };
            foreach (float pz in pinZs)
            {
                body.AddHexBolt(p.BluedSteel, p.DarkRecess, new Vector3( 0.033f, 0.000f, pz), Vector3.right, 0.0040f, 0.0024f);
                body.AddHexBolt(p.BluedSteel, p.DarkRecess, new Vector3(-0.033f, 0.000f, pz), Vector3.left,  0.0040f, 0.0024f);
            }

            // Left-side STANAG 5.56 emergency magwell port with spring dust flap
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(-0.036f, -0.012f, 0.096f), new Vector3(0.024f, 0.034f, 0.072f), 0.0035f, Quaternion.Euler(0f, 0f, 36f));
            body.AddBox(p.DarkRecess, new Vector3(-0.044f, -0.018f, 0.096f), new Vector3(0.008f, 0.022f, 0.056f), Quaternion.Euler(0f, 0f, 36f));

            // --- Hinged Ribbed Feed Tray Top Cover + MIL-STD-1913 Rail ---
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(0f, 0.074f, 0.010f), new Vector3(0.060f, 0.024f, 0.272f), 0.006f);
            // Rear top-cover hinge pin & textured release latches
            body.AddCylinder(p.BluedSteel, new Vector3(-0.036f, 0.070f, 0.145f), new Vector3(0.036f, 0.070f, 0.145f), 0.0065f, 0.0065f, 12);
            body.AddChamferedBox(p.BluedSteel, new Vector3(-0.034f, 0.074f, -0.105f), new Vector3(0.011f, 0.016f, 0.032f), 0.0025f);
            body.AddChamferedBox(p.BluedSteel, new Vector3( 0.034f, 0.074f, -0.105f), new Vector3(0.011f, 0.016f, 0.032f), 0.0025f);
            body.AddPicatinnyRail(p.BluedSteel, -0.098f, 0.132f, 0.085f, 0.022f, 0.0095f);

            // --- Removable Iron Sights (Rear Elevation Drum + Hooded Front Post) ---
            irons.AddChamferedBox(p.BluedSteel, new Vector3(0f, 0.100f, -0.115f), new Vector3(0.028f, 0.022f, 0.026f), 0.0025f);
            irons.AddKnurledDial(p.ParkerizedSteel, new Vector3(0.015f, 0.102f, -0.115f), Quaternion.Euler(0f, 90f, 0f), 0.010f, 0.0085f, 0.0010f, 16);
            irons.AddKnurledDial(p.ParkerizedSteel, new Vector3(-0.015f, 0.102f, -0.115f), Quaternion.Euler(0f, -90f, 0f), 0.010f, 0.0085f, 0.0010f, 16);
            irons.AddChamferedBox(p.BluedSteel, new Vector3(-0.012f, 0.114f, -0.115f), new Vector3(0.0045f, 0.017f, 0.015f), 0.001f);
            irons.AddChamferedBox(p.BluedSteel, new Vector3( 0.012f, 0.114f, -0.115f), new Vector3(0.0045f, 0.017f, 0.015f), 0.001f);
            // Front hooded sight tower on gas block
            irons.AddChamferedBox(p.BluedSteel, new Vector3(0f, 0.080f, 0.432f), new Vector3(0.020f, 0.042f, 0.024f), 0.0025f);
            irons.AddArchedShell(p.BluedSteel, 0.422f, 0.442f, 0.105f, 0.0125f, 0.0028f, -15f, 195f, 12);
            irons.AddCylinder(p.BluedSteel, new Vector3(0f, 0.095f, 0.432f), new Vector3(0f, 0.110f, 0.432f), 0.0020f, 0.0014f, 8);

            // --- Forward Trunnion & TRUE CURVED Perforated Barrel Heat Shield! ---
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(0f, 0.028f, 0.194f), new Vector3(0.060f, 0.068f, 0.044f), 0.0055f);
            // Smooth 14-segment curved polymer/steel barrel shroud arching over the barrel!
            body.AddArchedShell(p.TacticalPolymer, 0.210f, 0.416f, 0.046f, 0.0285f, 0.0045f, -5f, 185f, 16);
            // Dark circular/oval punched cooling vent holes along both sides of the curved heat shield!
            for (int i = 0; i < 9; i++)
            {
                float vz = 0.228f + i * 0.021f;
                foreach (float angDeg in new[] { 25f, 55f, 125f, 155f })
                {
                    float rad = angDeg * Mathf.Deg2Rad;
                    Vector3 n = new Vector3(Mathf.Cos(rad), Mathf.Sin(rad), 0f);
                    Vector3 hp = new Vector3(n.x * 0.0282f, 0.046f + n.y * 0.0282f, vz);
                    body.AddCylinder(p.DarkRecess, hp - n * 0.002f, hp + n * 0.0008f, 0.0052f, 0.0052f, 10, false, true);
                }
            }

            // --- Contoured Ribbed Polymer Lower Handguard + Side/Bottom Rails ---
            body.AddArchedShell(p.TacticalPolymer, 0.205f, 0.415f, 0.020f, 0.032f, 0.007f, 175f, 365f, 14);
            body.AddChamferedBox(p.TacticalPolymer, new Vector3(0f, 0.002f, 0.310f), new Vector3(0.058f, 0.036f, 0.210f), 0.008f);
            body.AddPicatinnyRail(p.BluedSteel, 0.220f, 0.388f, 0.005f, 0.019f, 0.008f,  0.030f, -90f);
            body.AddPicatinnyRail(p.BluedSteel, 0.220f, 0.388f, 0.005f, 0.019f, 0.008f, -0.030f,  90f);
            body.AddPicatinnyRail(p.BluedSteel, 0.230f, 0.385f, -0.016f, 0.019f, 0.0075f, 0f, 180f);

            // --- Heavy Quick-Change Stepped Barrel + Knurled Gas Regulator + Birdcage Flash Hider ---
            body.AddLathe(p.BluedSteel, new Vector3(0f, 0.046f, 0.185f), Quaternion.identity, new[]
            {
                new Vector2(0.000f, 0.0185f), new Vector2(0.055f, 0.0165f), new Vector2(0.072f, 0.0138f),
                new Vector2(0.235f, 0.0132f), new Vector2(0.255f, 0.0160f), new Vector2(0.275f, 0.0122f),
                new Vector2(0.416f, 0.0110f)
            }, 24);
            // Under-barrel gas tube + knurled gas regulator collar
            body.AddCylinder(p.ParkerizedSteel, new Vector3(0f, 0.012f, 0.200f), new Vector3(0f, 0.012f, 0.435f), 0.0108f, 0.0108f, 18);
            body.AddKnurledDial(p.BluedSteel, new Vector3(0f, 0.012f, 0.422f), Quaternion.identity, 0.034f, 0.0155f, 0.0014f, 18);
            body.AddCylinder(p.ParkerizedSteel, new Vector3(0f, 0.012f, 0.456f), new Vector3(0f, 0.012f, 0.478f), 0.0115f, 0.0095f, 16);
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, 0.036f, 0.432f), new Vector3(0.026f, 0.054f, 0.030f), 0.0035f);
            body.AddSlottedFlashHider(p.BluedSteel, p.CarbonFouled, new Vector3(0f, 0.046f, 0.598f), 0.058f, 0.0135f, 5);

            // --- Side-Angled Folding Carry Handle with Grooved Rubber Sleeve ---
            body.AddSweptTube(p.BluedSteel, new[]
            {
                new Vector3(0.024f, 0.064f, 0.215f),
                new Vector3(0.064f, 0.114f, 0.228f),
                new Vector3(0.064f, 0.114f, 0.314f)
            }, 0.0048f, 12);
            body.AddLathe(p.GripCheckered, new Vector3(0.064f, 0.114f, 0.236f), Quaternion.identity, new[]
            {
                new Vector2(0.000f, 0.0075f), new Vector2(0.008f, 0.0125f), new Vector2(0.016f, 0.0105f),
                new Vector2(0.024f, 0.0125f), new Vector2(0.032f, 0.0105f), new Vector2(0.040f, 0.0125f),
                new Vector2(0.048f, 0.0105f), new Vector2(0.056f, 0.0125f), new Vector2(0.064f, 0.0105f),
                new Vector2(0.072f, 0.0125f), new Vector2(0.078f, 0.0075f)
            }, 18);

            // --- Folded Steel Bipod with Telescoping Notched Legs & Cleat Feet ---
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, -0.026f, 0.415f), new Vector3(0.044f, 0.020f, 0.032f), 0.003f);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 piv = new Vector3(side * 0.024f, -0.028f, 0.415f);
                Vector3 mid = new Vector3(side * 0.028f, -0.032f, 0.305f);
                Vector3 ft  = new Vector3(side * 0.031f, -0.035f, 0.202f);
                body.AddCylinder(p.ParkerizedSteel, piv, mid, 0.0072f, 0.0072f, 12);
                body.AddCylinder(p.BluedSteel, mid, ft, 0.0056f, 0.0056f, 12);
                body.AddChamferedBox(p.BluedSteel, ft + new Vector3(0f, -0.004f, -0.012f), new Vector3(0.018f, 0.014f, 0.026f), 0.0025f);
            }

            // --- Contoured 200-Round OD-Green SAW Box Magazine (Tapered Soft-Bevel Profile!) ---
            body.AddRoundedLoft(p.OdGreenPolymer, new[]
            {
                new LoftSection(new Vector3(0.002f, -0.032f, 0.088f), 0.056f, 0.064f, 0f, 4.5f),
                new LoftSection(new Vector3(0.002f, -0.055f, 0.088f), 0.060f, 0.068f, 0f, 5.0f),
                new LoftSection(new Vector3(0.002f, -0.150f, 0.088f), 0.058f, 0.066f, 0f, 4.8f),
                new LoftSection(new Vector3(0.002f, -0.178f, 0.088f), 0.048f, 0.056f, 0f, 3.8f)
            }, 24, true, true);
            // Molded structural vertical ribs & polymer feed chute cap
            for (int i = -1; i <= 1; i++)
            {
                float rz = 0.088f + i * 0.034f;
                body.AddChamferedBox(p.OdGreenPolymer, new Vector3( 0.061f, -0.104f, rz), new Vector3(0.007f, 0.100f, 0.013f), 0.0025f);
                body.AddChamferedBox(p.OdGreenPolymer, new Vector3(-0.057f, -0.104f, rz), new Vector3(0.007f, 0.100f, 0.013f), 0.0025f);
            }
            body.AddChamferedBox(p.TacticalPolymer, new Vector3(-0.016f, -0.028f, 0.082f), new Vector3(0.068f, 0.024f, 0.088f), 0.0045f);

            // --- Live Linked 5.56x45mm NATO Brass & Copper Ammo Belt (9 Detailed Rounds!) ---
            int roundCount = 9;
            for (int i = 0; i < roundCount; i++)
            {
                float t = i / (float)(roundCount - 1);
                float bx = Mathf.Lerp(-0.055f, -0.032f, t) - Mathf.Sin(t * Mathf.PI) * 0.023f;
                float by = Mathf.Lerp(-0.026f, 0.056f, t);
                float bz = 0.078f;
                Quaternion qRound = Quaternion.Euler(0f, 0f, Mathf.Lerp(-24f, 14f, t));

                body.AddLathe(p.BrassCase, new Vector3(bx, by, bz - 0.024f), qRound, new[]
                {
                    new Vector2(0.000f, 0.0048f), new Vector2(0.0025f, 0.0042f), new Vector2(0.0045f, 0.0048f),
                    new Vector2(0.034f, 0.0045f), new Vector2(0.041f, 0.0031f), new Vector2(0.045f, 0.0031f)
                }, 14);
                body.AddLathe(p.CopperJacket, new Vector3(bx, by, bz + 0.020f), qRound, new[]
                {
                    new Vector2(0.000f, 0.0030f), new Vector2(0.007f, 0.0027f), new Vector2(0.014f, 0.0014f), new Vector2(0.0185f, 0.0003f)
                }, 14, false, true);
                body.AddChamferedBox(p.BluedSteel, new Vector3(bx, by, bz - 0.003f), new Vector3(0.0115f, 0.0102f, 0.0145f), 0.0018f, qRound);
            }

            // --- Organic Lofted Ergonomic SAW Pistol Grip (Smooth Contoured Palm Swell!) ---
            body.AddRoundedLoft(p.GripCheckered, new[]
            {
                new LoftSection(new Vector3(0f, -0.022f, -0.068f), 0.0165f, 0.026f, 14f, 2.6f),
                new LoftSection(new Vector3(0f, -0.048f, -0.074f), 0.0160f, 0.022f, 16f, 2.2f),
                new LoftSection(new Vector3(0f, -0.082f, -0.082f), 0.0180f, 0.024f, 15f, 2.2f), // palm swell
                new LoftSection(new Vector3(0f, -0.118f, -0.091f), 0.0170f, 0.023f, 14f, 2.4f),
                new LoftSection(new Vector3(0f, -0.128f, -0.094f), 0.0185f, 0.025f, 14f, 3.0f)  // flared grip floorplate
            }, 22, true, true);
            // Trigger guard + curved trigger + cross-bolt safety
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(0f, -0.056f, -0.020f), new Vector3(0.020f, 0.0055f, 0.056f), 0.0015f);
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(0f, -0.040f,  0.006f), new Vector3(0.020f, 0.034f, 0.0065f), 0.0015f);
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, -0.038f, -0.028f), new Vector3(0.0065f, 0.024f, 0.007f), 0.0015f, Quaternion.Euler(22f, 0f, 0f));

            // --- M249 Para Collapsible Tubular Stock + Contoured Rubber Buttpad ---
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(0f, 0.018f, -0.155f), new Vector3(0.056f, 0.070f, 0.040f), 0.0055f);
            body.AddLathe(p.BluedSteel, new Vector3(0f, 0.022f, -0.170f), Quaternion.Euler(0f, 180f, 0f), new[]
            {
                new Vector2(0.000f, 0.0185f), new Vector2(0.060f, 0.0165f), new Vector2(0.075f, 0.0140f)
            }, 18);
            body.AddCylinder(p.ChromeRod, new Vector3(-0.022f, 0.040f, -0.165f), new Vector3(-0.022f, 0.035f, -0.372f), 0.0082f, 0.0082f, 16);
            body.AddCylinder(p.ChromeRod, new Vector3( 0.022f, 0.040f, -0.165f), new Vector3( 0.022f, 0.035f, -0.372f), 0.0082f, 0.0082f, 16);
            body.AddCylinder(p.ParkerizedSteel, new Vector3(0f, -0.006f, -0.170f), new Vector3(0f, -0.056f, -0.368f), 0.0078f, 0.0078f, 14);
            // Smooth contoured Para buttplate & ribbed shoulder pad
            body.AddRoundedLoft(p.TacticalPolymer, new[]
            {
                new LoftSection(new Vector3(0f,  0.050f, -0.382f), 0.021f, 0.018f, 0f, 3.0f),
                new LoftSection(new Vector3(0f, -0.014f, -0.386f), 0.023f, 0.020f, 0f, 3.2f),
                new LoftSection(new Vector3(0f, -0.074f, -0.384f), 0.020f, 0.018f, 0f, 3.0f)
            }, 20, true, true);
            body.AddChamferedBox(p.GripCheckered, new Vector3(0f, -0.014f, -0.402f), new Vector3(0.042f, 0.122f, 0.014f), 0.005f);
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, 0.055f, -0.335f), new Vector3(0.038f, 0.0065f, 0.095f), 0.002f);

            return SaveWeaponPrefab("LMG_M249_SAW", LmgDir, body, irons, null);
        }

        // =========================================================================
        // 2. DMR — Mk 14 Mod 0 EBR (Sage International) — High-Realism Edition
        // =========================================================================
        private static GameObject BuildAndSaveMk14Ebr(MaterialPalette p)
        {
            MultiMeshBuilder body = new MultiMeshBuilder();
            MultiMeshBuilder irons = new MultiMeshBuilder();

            // --- Sculpted Sage International Anodized Gunmetal Aluminum EBR Chassis ---
            body.AddChamferedBox(p.TitaniumChassis, new Vector3(0f, 0.006f, -0.015f), new Vector3(0.052f, 0.058f, 0.215f), 0.006f);
            // Sculpted side chassis relief pockets & CNC hex fasteners
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3( 0.026f, 0.002f, -0.025f), new Vector3(0.004f, 0.022f, 0.145f), 0.0015f);
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(-0.026f, 0.002f, -0.025f), new Vector3(0.004f, 0.022f, 0.145f), 0.0015f);
            foreach (float bz in new[] { -0.095f, -0.030f, 0.068f, 0.115f, 0.342f })
            {
                body.AddHexBolt(p.BluedSteel, p.DarkRecess, new Vector3( 0.026f, -0.008f, bz), Vector3.right, 0.0036f, 0.0020f);
                body.AddHexBolt(p.BluedSteel, p.DarkRecess, new Vector3(-0.026f, -0.008f, bz), Vector3.left,  0.0036f, 0.0020f);
            }

            // Forward CNC aluminum forend + TRUE CURVED perforated top barrel handguard shroud!
            body.AddChamferedBox(p.TitaniumChassis, new Vector3(0f, 0.010f, 0.228f), new Vector3(0.050f, 0.048f, 0.278f), 0.0065f);
            body.AddArchedShell(p.TacticalPolymer, 0.105f, 0.352f, 0.032f, 0.022f, 0.0038f, 10f, 170f, 14);
            // Side CNC cooling vent cutouts along aluminum forend
            for (int i = 0; i < 6; i++)
            {
                float vz = 0.125f + i * 0.038f;
                body.AddBox(p.DarkRecess, new Vector3( 0.0250f, 0.015f, vz), new Vector3(0.003f, 0.014f, 0.023f));
                body.AddBox(p.DarkRecess, new Vector3(-0.0250f, 0.015f, vz), new Vector3(0.003f, 0.014f, 0.023f));
            }
            // Ribbed KAC-style matte black polymer rail covers
            body.AddChamferedBox(p.GripCheckered, new Vector3( 0.027f, -0.002f, 0.225f), new Vector3(0.008f, 0.020f, 0.165f), 0.0025f);
            body.AddChamferedBox(p.GripCheckered, new Vector3(-0.027f, -0.002f, 0.225f), new Vector3(0.008f, 0.020f, 0.165f), 0.0025f);

            // Quad MIL-STD-1913 Picatinny Rails + Cantilever Scope Bridge Mount
            body.AddPicatinnyRail(p.BluedSteel, 0.055f, 0.358f, 0.046f, 0.021f, 0.0092f);
            body.AddPicatinnyRail(p.BluedSteel, 0.120f, 0.350f, 0.018f, 0.018f, 0.0072f,  0.026f, -90f);
            body.AddPicatinnyRail(p.BluedSteel, 0.120f, 0.350f, 0.018f, 0.018f, 0.0072f, -0.026f,  90f);
            body.AddPicatinnyRail(p.BluedSteel, 0.140f, 0.355f, -0.015f, 0.020f, 0.0082f, 0f, 180f);
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, 0.055f, -0.010f), new Vector3(0.024f, 0.011f, 0.145f), 0.0022f);
            body.AddPicatinnyRail(p.BluedSteel, -0.075f, 0.058f, 0.060f, 0.021f, 0.0088f);

            // --- Classic Exposed M14 Receiver, Open Breech, Fluted Bolt & Curved S-Hook Op-Rod ---
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(0f, 0.036f, -0.035f), new Vector3(0.043f, 0.030f, 0.165f), 0.005f);
            body.AddBox(p.DarkRecess, new Vector3(0f, 0.049f, -0.015f), new Vector3(0.027f, 0.011f, 0.088f));
            body.AddCylinder(p.ChromeRod, new Vector3(0f, 0.043f, -0.058f), new Vector3(0f, 0.043f, 0.024f), 0.010f, 0.010f, 18);
            // Smooth swept M14 operating rod & curved charging handle hook!
            body.AddSweptTube(p.BluedSteel, new[]
            {
                new Vector3(0.025f, 0.022f, 0.340f),
                new Vector3(0.025f, 0.028f, 0.085f),
                new Vector3(0.027f, 0.035f, 0.028f),
                new Vector3(0.044f, 0.038f, 0.015f),
                new Vector3(0.050f, 0.038f, 0.004f)
            }, 0.0054f, 12);

            // --- Removable M14 National Match Iron Sights ---
            irons.AddChamferedBox(p.BluedSteel, new Vector3(0f, 0.063f, -0.098f), new Vector3(0.032f, 0.024f, 0.024f), 0.0025f);
            irons.AddKnurledDial(p.ParkerizedSteel, new Vector3(0.016f, 0.062f, -0.098f), Quaternion.Euler(0f, 90f, 0f), 0.009f, 0.0085f, 0.0009f, 16);
            irons.AddKnurledDial(p.ParkerizedSteel, new Vector3(-0.016f, 0.062f, -0.098f), Quaternion.Euler(0f, -90f, 0f), 0.009f, 0.0085f, 0.0009f, 16);
            irons.AddChamferedBox(p.BluedSteel, new Vector3(0f, 0.052f, 0.562f), new Vector3(0.015f, 0.035f, 0.022f), 0.002f);
            irons.AddChamferedBox(p.BluedSteel, new Vector3(-0.0075f, 0.071f, 0.562f), new Vector3(0.0032f, 0.017f, 0.014f), 0.0008f);
            irons.AddChamferedBox(p.BluedSteel, new Vector3( 0.0075f, 0.071f, 0.562f), new Vector3(0.0032f, 0.017f, 0.014f), 0.0008f);
            irons.AddBox(p.BluedSteel, new Vector3(0f, 0.069f, 0.562f), new Vector3(0.0024f, 0.015f, 0.004f));

            // --- 18" Heavy Match Barrel + M14 Gas Cylinder + Knurled Gas Plug + Vortex Flash Hider ---
            body.AddLathe(p.BluedSteel, new Vector3(0f, 0.032f, 0.340f), Quaternion.identity, new[]
            {
                new Vector2(0.000f, 0.0145f), new Vector2(0.080f, 0.0130f), new Vector2(0.180f, 0.0118f), new Vector2(0.245f, 0.0115f)
            }, 24);
            body.AddLathe(p.ParkerizedSteel, new Vector3(0f, 0.008f, 0.355f), Quaternion.identity, new[]
            {
                new Vector2(0.000f, 0.0125f), new Vector2(0.015f, 0.0135f), new Vector2(0.115f, 0.0135f), new Vector2(0.125f, 0.0110f)
            }, 20);
            body.AddKnurledDial(p.BluedSteel, new Vector3(0f, 0.008f, 0.480f), Quaternion.identity, 0.028f, 0.0118f, 0.0010f, 16);
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, 0.020f, 0.455f), new Vector3(0.024f, 0.044f, 0.024f), 0.003f);
            body.AddSlottedFlashHider(p.BluedSteel, p.CarbonFouled, new Vector3(0f, 0.032f, 0.580f), 0.068f, 0.0138f, 5);

            // --- Folded Harris-style Bipod with Spring Coils & Rubber Feet ---
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, -0.030f, 0.315f), new Vector3(0.036f, 0.016f, 0.036f), 0.0025f);
            for (int side = -1; side <= 1; side += 2)
            {
                body.AddCylinder(p.ParkerizedSteel, new Vector3(side * 0.021f, -0.032f, 0.315f), new Vector3(side * 0.027f, -0.040f, 0.468f), 0.0062f, 0.0056f, 14);
                body.AddCylinder(p.GripCheckered, new Vector3(side * 0.027f, -0.040f, 0.464f), new Vector3(side * 0.027f, -0.040f, 0.484f), 0.0092f, 0.0082f, 14);
            }

            // --- 20-Round 7.62x51mm NATO Stamped Steel Box Magazine ---
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, -0.098f, 0.045f), new Vector3(0.030f, 0.145f, 0.078f), 0.0035f, Quaternion.Euler(4f, 0f, 0f));
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3( 0.0155f, -0.095f, 0.036f), new Vector3(0.0035f, 0.118f, 0.012f), 0.0008f, Quaternion.Euler(4f, 0f, 0f));
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(-0.0155f, -0.095f, 0.036f), new Vector3(0.0035f, 0.118f, 0.012f), 0.0008f, Quaternion.Euler(4f, 0f, 0f));
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3( 0.0155f, -0.095f, 0.062f), new Vector3(0.0035f, 0.118f, 0.010f), 0.0008f, Quaternion.Euler(4f, 0f, 0f));
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(-0.0155f, -0.095f, 0.062f), new Vector3(0.0035f, 0.118f, 0.010f), 0.0008f, Quaternion.Euler(4f, 0f, 0f));
            body.AddChamferedBox(p.TacticalPolymer, new Vector3(0f, -0.172f, 0.050f), new Vector3(0.035f, 0.012f, 0.084f), 0.0025f, Quaternion.Euler(4f, 0f, 0f));

            // --- Organic Contoured ERGO Tactical Pistol Grip & Trigger Guard ---
            body.AddRoundedLoft(p.GripCheckered, new[]
            {
                new LoftSection(new Vector3(0f, -0.022f, -0.092f), 0.0160f, 0.025f, 15f, 2.4f),
                new LoftSection(new Vector3(0f, -0.048f, -0.098f), 0.0152f, 0.021f, 17f, 2.0f),
                new LoftSection(new Vector3(0f, -0.084f, -0.107f), 0.0176f, 0.023f, 16f, 2.1f), // palm swell
                new LoftSection(new Vector3(0f, -0.120f, -0.116f), 0.0165f, 0.022f, 15f, 2.3f),
                new LoftSection(new Vector3(0f, -0.130f, -0.119f), 0.0180f, 0.024f, 15f, 3.0f)
            }, 22, true, true);
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(0f, -0.058f, -0.038f), new Vector3(0.019f, 0.0055f, 0.062f), 0.0014f);
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(0f, -0.042f, -0.010f), new Vector3(0.019f, 0.034f, 0.0065f), 0.0014f);
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, -0.040f, -0.044f), new Vector3(0.006f, 0.024f, 0.0065f), 0.0014f, Quaternion.Euler(20f, 0f, 0f));

            // --- Sage EBR Telescoping Dual-Rod Stock + CURVED Kydex Cheek Riser Saddle! ---
            body.AddChamferedBox(p.TitaniumChassis, new Vector3(0f, 0.008f, -0.134f), new Vector3(0.054f, 0.050f, 0.032f), 0.0045f);
            body.AddCylinder(p.ChromeRod, new Vector3(-0.023f, 0.014f, -0.145f), new Vector3(-0.023f, 0.014f, -0.345f), 0.0064f, 0.0064f, 16);
            body.AddCylinder(p.ChromeRod, new Vector3( 0.023f, 0.014f, -0.145f), new Vector3( 0.023f, 0.014f, -0.345f), 0.0064f, 0.0064f, 16);
            body.AddCylinder(p.TacticalPolymer, new Vector3(0f, -0.002f, -0.145f), new Vector3(0f, -0.006f, -0.345f), 0.017f, 0.017f, 18);

            // TRUE CURVED Kydex cheek rest saddle arching smoothly over stock + knurled thumbwheels!
            body.AddArchedShell(p.TacticalPolymer, -0.326f, -0.190f, 0.026f, 0.025f, 0.006f, -15f, 195f, 16);
            body.AddKnurledDial(p.BluedSteel, new Vector3( 0.023f, 0.028f, -0.232f), Quaternion.Euler(0f,  90f, 0f), 0.008f, 0.0085f, 0.0010f, 16);
            body.AddKnurledDial(p.BluedSteel, new Vector3(-0.023f, 0.028f, -0.232f), Quaternion.Euler(0f, -90f, 0f), 0.008f, 0.0085f, 0.0010f, 16);
            body.AddKnurledDial(p.BluedSteel, new Vector3( 0.023f, 0.028f, -0.285f), Quaternion.Euler(0f,  90f, 0f), 0.008f, 0.0085f, 0.0010f, 16);
            body.AddKnurledDial(p.BluedSteel, new Vector3(-0.023f, 0.028f, -0.285f), Quaternion.Euler(0f, -90f, 0f), 0.008f, 0.0085f, 0.0010f, 16);

            // Contoured buttstock end-block + rubber recoil pad
            body.AddRoundedLoft(p.TacticalPolymer, new[]
            {
                new LoftSection(new Vector3(0f,  0.038f, -0.358f), 0.021f, 0.020f, 0f, 3.2f),
                new LoftSection(new Vector3(0f, -0.018f, -0.362f), 0.022f, 0.021f, 0f, 3.4f),
                new LoftSection(new Vector3(0f, -0.072f, -0.360f), 0.019f, 0.019f, 0f, 3.0f)
            }, 20, true, true);
            body.AddChamferedBox(p.GripCheckered, new Vector3(0f, -0.018f, -0.382f), new Vector3(0.041f, 0.112f, 0.015f), 0.005f);

            return SaveWeaponPrefab("DMR_MK14_EBR", DmrDir, body, irons, null);
        }

        // =========================================================================
        // 3. SR — Accuracy International AX50 (.50 BMG) — High-Realism Edition
        // =========================================================================
        private static GameObject BuildAndSaveAx50(MaterialPalette p)
        {
            MultiMeshBuilder body = new MultiMeshBuilder();
            MultiMeshBuilder scope = new MultiMeshBuilder();

            // --- FDE Dark Earth Monolithic Chassis + Heavy Faceted Blued Steel .50 BMG Action ---
            body.AddChamferedBox(p.FdeCerakote, new Vector3(0f, -0.004f, 0.010f), new Vector3(0.060f, 0.050f, 0.298f), 0.007f);
            body.AddChamferedBox(p.FdeCerakote, new Vector3(0f, -0.036f, 0.072f), new Vector3(0.054f, 0.042f, 0.132f), 0.006f);
            // Matte black polymer chassis side grip inlays & hex action bolts!
            body.AddChamferedBox(p.TacticalPolymer, new Vector3( 0.030f, -0.005f, -0.055f), new Vector3(0.004f, 0.032f, 0.120f), 0.0015f);
            body.AddChamferedBox(p.TacticalPolymer, new Vector3(-0.030f, -0.005f, -0.055f), new Vector3(0.004f, 0.032f, 0.120f), 0.0015f);
            foreach (float bz in new[] { -0.105f, -0.045f, 0.015f, 0.135f, 0.170f })
            {
                body.AddHexBolt(p.BluedSteel, p.DarkRecess, new Vector3( 0.030f, -0.006f, bz), Vector3.right, 0.0038f, 0.0022f);
                body.AddHexBolt(p.BluedSteel, p.DarkRecess, new Vector3(-0.030f, -0.006f, bz), Vector3.left,  0.0038f, 0.0022f);
            }

            // Faceted heavy steel .50 BMG bolt-action receiver
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, 0.038f, 0.008f), new Vector3(0.052f, 0.054f, 0.278f), 0.0085f);
            // Ejection port + exposed fluted chrome bolt body
            body.AddBox(p.DarkRecess, new Vector3(0.025f, 0.042f, 0.048f), new Vector3(0.005f, 0.025f, 0.118f));
            body.AddFlutedBarrel(p.ChromeRod, new Vector3(0.006f, 0.042f, -0.015f), 0.120f, 0.0135f, 0.0016f, 6, 6);
            // Stepped rear bolt shroud & 3-position wing safety
            body.AddLathe(p.ParkerizedSteel, new Vector3(0f, 0.040f, -0.156f), Quaternion.identity, new[]
            {
                new Vector2(0.000f, 0.015f), new Vector2(0.024f, 0.019f), new Vector2(0.034f, 0.018f)
            }, 20);
            // Swept-back AI bolt handle + contoured knurled tactical bolt knob!
            Vector3 b0 = new Vector3(0.023f, 0.040f, -0.094f);
            Vector3 b1 = new Vector3(0.054f, 0.025f, -0.112f);
            Vector3 b2 = new Vector3(0.066f, 0.000f, -0.122f);
            body.AddSweptTube(p.BluedSteel, new[] { b0, b1, b2 }, 0.0058f, 14);
            body.AddLathe(p.GripCheckered, b2, Quaternion.LookRotation((b2 - b1).normalized), new[]
            {
                new Vector2(-0.004f, 0.0065f), new Vector2(0.004f, 0.0125f), new Vector2(0.012f, 0.0140f),
                new Vector2( 0.020f, 0.0115f), new Vector2(0.025f, 0.0042f)
            }, 20);

            // --- Signature AI AX50 Octagonal KeySlot Ventilated FDE Forend ---
            body.AddChamferedBox(p.FdeCerakote, new Vector3(0f, 0.036f, 0.345f), new Vector3(0.063f, 0.063f, 0.395f), 0.018f);
            // Keyhole-shaped KeySlot vents (circle + slot!) along sides & upper diagonals
            for (int i = 0; i < 8; i++)
            {
                float kz = 0.180f + i * 0.044f;
                // Side KeySlots (circle + narrow slot)
                body.AddBox(p.DarkRecess, new Vector3( 0.0315f, 0.036f, kz - 0.004f), new Vector3(0.003f, 0.0085f, 0.018f));
                body.AddBox(p.DarkRecess, new Vector3(-0.0315f, 0.036f, kz - 0.004f), new Vector3(0.003f, 0.0085f, 0.018f));
                body.AddCylinder(p.DarkRecess, new Vector3( 0.030f, 0.036f, kz + 0.007f), new Vector3( 0.0322f, 0.036f, kz + 0.007f), 0.0062f, 0.0062f, 10);
                body.AddCylinder(p.DarkRecess, new Vector3(-0.030f, 0.036f, kz + 0.007f), new Vector3(-0.0322f, 0.036f, kz + 0.007f), 0.0062f, 0.0062f, 10);
                // Upper diagonal KeySlots
                body.AddBox(p.DarkRecess, new Vector3( 0.0218f, 0.0578f, kz), new Vector3(0.0085f, 0.0085f, 0.022f), Quaternion.Euler(0f, 0f, -45f));
                body.AddBox(p.DarkRecess, new Vector3(-0.0218f, 0.0578f, kz), new Vector3(0.0085f, 0.0085f, 0.022f), Quaternion.Euler(0f, 0f,  45f));
            }
            // Forward dark steel forend nose collar & side Picatinny accessory rails
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, 0.036f, 0.542f), new Vector3(0.060f, 0.060f, 0.012f), 0.017f);
            body.AddPicatinnyRail(p.BluedSteel, 0.415f, 0.528f, 0.036f, 0.017f, 0.0072f,  0.0325f, -90f);
            body.AddPicatinnyRail(p.BluedSteel, 0.415f, 0.528f, 0.036f, 0.017f, 0.0072f, -0.0325f,  90f);
            // Full-length continuous 30-MOA top Picatinny rail
            body.AddPicatinnyRail(p.BluedSteel, -0.125f, 0.538f, 0.066f, 0.022f, 0.0095f);

            // --- Heavy Free-Floating 8-Flute .50 BMG Barrel + Swept-Baffle .50 BMG Brake! ---
            body.AddCylinder(p.BluedSteel, new Vector3(0f, 0.038f, 0.525f), new Vector3(0f, 0.038f, 0.575f), 0.0195f, 0.0182f, 24);
            body.AddFlutedBarrel(p.BluedSteel, new Vector3(0f, 0.038f, 0.565f), 0.345f, 0.0178f, 0.0034f, 8, 10);
            body.AddAngledBaffleBrake(p.ParkerizedSteel, p.CarbonFouled, new Vector3(0f, 0.038f, 0.908f), 0.122f, 0.058f, 0.044f, 3);

            // --- Heavy-Duty Atlas/AI Tactical Sniper Bipod ---
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, -0.005f, 0.485f), new Vector3(0.046f, 0.022f, 0.044f), 0.0035f);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 hip = new Vector3(side * 0.027f, -0.010f, 0.485f);
                Vector3 knee = new Vector3(side * 0.037f, -0.022f, 0.712f);
                body.AddCylinder(p.ParkerizedSteel, hip, knee, 0.0085f, 0.0072f, 16);
                body.AddKnurledDial(p.BluedSteel, Vector3.Lerp(hip, knee, 0.52f), Quaternion.LookRotation((knee - hip).normalized), 0.022f, 0.0105f, 0.0010f, 16);
                body.AddLathe(p.GripCheckered, knee, Quaternion.LookRotation((knee - hip).normalized), new[]
                {
                    new Vector2(0.000f, 0.009f), new Vector2(0.008f, 0.013f), new Vector2(0.026f, 0.012f), new Vector2(0.030f, 0.008f)
                }, 16);
            }

            // --- Heavy 5-Round .50 BMG Steel Box Magazine ---
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, -0.102f, 0.072f), new Vector3(0.036f, 0.125f, 0.112f), 0.004f, Quaternion.Euler(2f, 0f, 0f));
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3( 0.0185f, -0.098f, 0.072f), new Vector3(0.0035f, 0.095f, 0.022f), 0.0008f);
            body.AddChamferedBox(p.ParkerizedSteel, new Vector3(-0.0185f, -0.098f, 0.072f), new Vector3(0.0035f, 0.095f, 0.022f), 0.0008f);
            body.AddChamferedBox(p.TacticalPolymer, new Vector3(0f, -0.165f, 0.074f), new Vector3(0.042f, 0.016f, 0.120f), 0.0035f);

            // --- Organic Contoured Precision Vertical Sniper Grip & Winter Trigger Guard ---
            body.AddRoundedLoft(p.GripCheckered, new[]
            {
                new LoftSection(new Vector3(0f, -0.024f, -0.095f), 0.0175f, 0.026f, 10f, 2.4f),
                new LoftSection(new Vector3(0f, -0.054f, -0.100f), 0.0165f, 0.022f, 11f, 2.1f),
                new LoftSection(new Vector3(0f, -0.092f, -0.106f), 0.0190f, 0.025f, 10f, 2.1f), // ergonomic sniper palm swell
                new LoftSection(new Vector3(0f, -0.128f, -0.112f), 0.0178f, 0.024f, 10f, 2.4f),
                new LoftSection(new Vector3(0f, -0.138f, -0.114f), 0.0195f, 0.026f, 10f, 3.0f)
            }, 22, true, true);
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, -0.064f, -0.032f), new Vector3(0.021f, 0.0065f, 0.076f), 0.0018f);
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, -0.042f,  0.004f), new Vector3(0.021f, 0.046f, 0.0075f), 0.0018f);
            body.AddChamferedBox(p.ChromeRod, new Vector3(0f, -0.042f, -0.046f), new Vector3(0.006f, 0.026f, 0.0065f), 0.0012f, Quaternion.Euler(14f, 0f, 0f));

            // --- Sculpted AI Folding Precision Stock (Curved Cheek Saddle, Knurled Wheels & Rear Monopod!) ---
            body.AddChamferedBox(p.BluedSteel, new Vector3(0f, 0.010f, -0.156f), new Vector3(0.056f, 0.058f, 0.034f), 0.005f);
            body.AddCylinder(p.ParkerizedSteel, new Vector3(0.028f, -0.016f, -0.156f), new Vector3(0.028f, 0.036f, -0.156f), 0.008f, 0.008f, 14); // folding hinge knuckle
            body.AddChamferedBox(p.FdeCerakote, new Vector3(0f, 0.024f, -0.295f), new Vector3(0.043f, 0.030f, 0.255f), 0.006f);
            body.AddExtrudedYZ(p.FdeCerakote, new[]
            {
                new Vector2(-0.165f, -0.014f), new Vector2(-0.165f, -0.035f),
                new Vector2(-0.365f, -0.086f), new Vector2(-0.422f, -0.086f),
                new Vector2(-0.422f, -0.062f), new Vector2(-0.365f, -0.062f)
            }, 0f, 0.036f);
            body.AddChamferedBox(p.FdeCerakote, new Vector3(0f, -0.026f, -0.415f), new Vector3(0.043f, 0.130f, 0.034f), 0.006f);
            body.AddChamferedBox(p.TacticalPolymer, new Vector3(0f, -0.026f, -0.436f), new Vector3(0.042f, 0.128f, 0.012f), 0.0035f);
            body.AddChamferedBox(p.GripCheckered, new Vector3(0f, -0.026f, -0.452f), new Vector3(0.043f, 0.132f, 0.022f), 0.006f);
            // Smooth CURVED cheek-rest saddle on twin chrome steel posts + knurled adjustment wheel!
            body.AddCylinder(p.ChromeRod, new Vector3(0f, 0.032f, -0.255f), new Vector3(0f, 0.060f, -0.255f), 0.006f, 0.006f, 12);
            body.AddCylinder(p.ChromeRod, new Vector3(0f, 0.032f, -0.345f), new Vector3(0f, 0.060f, -0.345f), 0.006f, 0.006f, 12);
            body.AddArchedShell(p.TacticalPolymer, -0.372f, -0.226f, 0.048f, 0.025f, 0.007f, -15f, 195f, 16);
            body.AddKnurledDial(p.BluedSteel, new Vector3(0.022f, 0.024f, -0.300f), Quaternion.Euler(0f, 90f, 0f), 0.014f, 0.0115f, 0.0012f, 20);
            // Knurled rear monopod adjuster
            body.AddKnurledDial(p.BluedSteel, new Vector3(0f, -0.086f, -0.392f), Quaternion.Euler(90f, 0f, 0f), 0.028f, 0.0105f, 0.0011f, 18);

            // --- Hyper-Detailed Schmidt & Bender PM II 5-25x56 Scope in Spuhr Mount (Torx Bolts + Knurled Turrets!) ---
            float scopeY = 0.122f;
            scope.AddChamferedBox(p.ParkerizedSteel, new Vector3(0f, 0.084f, 0.035f), new Vector3(0.036f, 0.017f, 0.145f), 0.0028f);
            foreach (float rz in new[] { -0.018f, 0.088f })
            {
                scope.AddChamferedBox(p.ParkerizedSteel, new Vector3(0f, 0.101f, rz), new Vector3(0.037f, 0.023f, 0.024f), 0.0028f);
                scope.AddLathe(p.ParkerizedSteel, new Vector3(0f, scopeY, rz - 0.013f), Quaternion.identity, new[]
                {
                    new Vector2(0.000f, 0.0235f), new Vector2(0.026f, 0.0235f)
                }, 24);
                // Side Spuhr clamping ears + Torx screws!
                scope.AddChamferedBox(p.BluedSteel, new Vector3( 0.024f, scopeY, rz), new Vector3(0.008f, 0.012f, 0.022f), 0.0015f);
                scope.AddChamferedBox(p.BluedSteel, new Vector3(-0.024f, scopeY, rz), new Vector3(0.008f, 0.012f, 0.022f), 0.0015f);
                scope.AddHexBolt(p.ChromeRod, p.DarkRecess, new Vector3( 0.025f, scopeY + 0.006f, rz - 0.006f), Vector3.up, 0.0024f, 0.0018f);
                scope.AddHexBolt(p.ChromeRod, p.DarkRecess, new Vector3( 0.025f, scopeY + 0.006f, rz + 0.006f), Vector3.up, 0.0024f, 0.0018f);
                scope.AddHexBolt(p.ChromeRod, p.DarkRecess, new Vector3(-0.025f, scopeY + 0.006f, rz - 0.006f), Vector3.up, 0.0024f, 0.0018f);
                scope.AddHexBolt(p.ChromeRod, p.DarkRecess, new Vector3(-0.025f, scopeY + 0.006f, rz + 0.006f), Vector3.up, 0.0024f, 0.0018f);
            }
            // Main 34mm tube + tapered 56mm objective bell + sunshade
            scope.AddLathe(p.BluedSteel, new Vector3(0f, scopeY, -0.145f), Quaternion.identity, new[]
            {
                new Vector2(0.000f, 0.0235f), new Vector2(0.048f, 0.0235f),
                new Vector2(0.056f, 0.0250f), new Vector2(0.074f, 0.0250f),
                new Vector2(0.088f, 0.0185f), new Vector2(0.282f, 0.0185f),
                new Vector2(0.326f, 0.0335f), new Vector2(0.416f, 0.0335f), new Vector2(0.422f, 0.0315f)
            }, 32);
            // Knurled magnification power ring + throw lever!
            scope.AddKnurledDial(p.GripCheckered, new Vector3(0f, scopeY, -0.090f), Quaternion.identity, 0.018f, 0.0268f, 0.0015f, 28);
            scope.AddCylinder(p.BluedSteel, new Vector3(0f, scopeY + 0.024f, -0.081f), new Vector3(0.012f, scopeY + 0.038f, -0.081f), 0.0035f, 0.0042f, 10);
            // Deeply recessed multi-coated emerald optical glass lenses
            scope.AddCylinder(p.DarkRecess, new Vector3(0f, scopeY, 0.245f), new Vector3(0f, scopeY, 0.277f), 0.0305f, 0.0305f, 28, false, false);
            scope.AddCylinder(p.ScopeLens,  new Vector3(0f, scopeY, 0.246f), new Vector3(0f, scopeY, 0.250f), 0.0298f, 0.0298f, 28);
            scope.AddCylinder(p.ScopeLens,  new Vector3(0f, scopeY, -0.144f), new Vector3(0f, scopeY, -0.140f), 0.0195f, 0.0195f, 24);

            // Turret Saddle + TRUE 3D KNURLED Elevation, Windage, & Parallax Turrets + White Marking Rings!
            scope.AddChamferedBox(p.BluedSteel, new Vector3(0f, scopeY, 0.035f), new Vector3(0.042f, 0.042f, 0.042f), 0.0045f);
            // Top Double-Turn Elevation Turret
            scope.AddCylinder(p.WhiteMarking, new Vector3(0f, scopeY + 0.021f, 0.035f), new Vector3(0f, scopeY + 0.024f, 0.035f), 0.0168f, 0.0168f, 24);
            scope.AddKnurledDial(p.ParkerizedSteel, new Vector3(0f, scopeY + 0.023f, 0.035f), Quaternion.Euler(-90f, 0f, 0f), 0.024f, 0.0185f, 0.0014f, 28);
            // Right Windage Turret
            scope.AddCylinder(p.WhiteMarking, new Vector3(0.021f, scopeY, 0.035f), new Vector3(0.0235f, scopeY, 0.035f), 0.0148f, 0.0148f, 24);
            scope.AddKnurledDial(p.ParkerizedSteel, new Vector3(0.023f, scopeY, 0.035f), Quaternion.Euler(0f, 90f, 0f), 0.020f, 0.0162f, 0.0012f, 24);
            // Left Parallax / Illumination Turret
            scope.AddCylinder(p.WhiteMarking, new Vector3(-0.021f, scopeY, 0.035f), new Vector3(-0.0235f, scopeY, 0.035f), 0.0148f, 0.0148f, 24);
            scope.AddKnurledDial(p.ParkerizedSteel, new Vector3(-0.023f, scopeY, 0.035f), Quaternion.Euler(0f, -90f, 0f), 0.022f, 0.0165f, 0.0012f, 24);

            return SaveWeaponPrefab("SR_AX50", SrDir, body, null, scope);
        }

        // =========================================================================
        // PREFAB & MESH SAVING (Preserves GUIDs & guarantees zero empty refs)
        // =========================================================================
        private static GameObject SaveWeaponPrefab(string name, string folder, MultiMeshBuilder bodyBuilder, MultiMeshBuilder ironsBuilder, MultiMeshBuilder scopeBuilder)
        {
            GameObject root = new GameObject(name);
            SaveSubMeshChild(root.transform, "ReceiverAndBody", bodyBuilder, Path.Combine(folder, $"{name}_BodyMesh.asset"));
            if (ironsBuilder != null)
                SaveSubMeshChild(root.transform, "IronSights", ironsBuilder, Path.Combine(folder, $"{name}_IronSightsMesh.asset"));
            if (scopeBuilder != null)
                SaveSubMeshChild(root.transform, "DefaultScope", scopeBuilder, Path.Combine(folder, $"{name}_ScopeMesh.asset"));

            AssetDatabase.SaveAssets();

            string prefabPath = $"{folder}/{name}.prefab".Replace("\\", "/");
            if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) != null)
                AssetDatabase.DeleteAsset(prefabPath);
            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            return savedPrefab;
        }

        private static void SaveSubMeshChild(Transform parent, string childName, MultiMeshBuilder builder, string meshAssetPath)
        {
            meshAssetPath = meshAssetPath.Replace("\\", "/");
            string fileMeshName = Path.GetFileNameWithoutExtension(meshAssetPath);
            Mesh builtMesh = builder.BuildMesh(fileMeshName, out Material[] mats);

            Mesh assetMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshAssetPath);
            if (assetMesh != null)
            {
                assetMesh.Clear();
                assetMesh.indexFormat = builtMesh.indexFormat;
                assetMesh.SetVertices(builtMesh.vertices);
                assetMesh.SetNormals(builtMesh.normals);
                assetMesh.SetUVs(0, builtMesh.uv);
                assetMesh.SetTangents(builtMesh.tangents);
                assetMesh.subMeshCount = builtMesh.subMeshCount;
                for (int i = 0; i < builtMesh.subMeshCount; i++)
                    assetMesh.SetTriangles(builtMesh.GetTriangles(i), i);
                assetMesh.RecalculateBounds();
                assetMesh.name = fileMeshName;
                EditorUtility.SetDirty(assetMesh);
                UnityEngine.Object.DestroyImmediate(builtMesh);
            }
            else
            {
                AssetDatabase.CreateAsset(builtMesh, meshAssetPath);
                assetMesh = builtMesh;
            }

            GameObject go = new GameObject(childName);
            go.transform.SetParent(parent, false);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = assetMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
        }

        // =========================================================================
        // 1024px PHOTOREALISTIC PBR TEXTURE MAPS (Albedo + MetallicGloss + Normal)
        // =========================================================================
        private static MaterialPalette CreateOrLoadPalette()
        {
            const int S = 1024;
            Texture2D metalA   = EnsureAlbedo("Tex_Gunmetal_HQ_A.png",   S, new Color(0.92f, 0.93f, 0.95f), 0.11f, brushed: true);
            Texture2D metalMG  = EnsureMetallicGloss("Tex_Gunmetal_HQ_MG.png", S, 0.84f, 0.56f, 0.18f, brushed: true);
            Texture2D metalN   = EnsureNormal("Tex_Gunmetal_HQ_N.png",   S, pattern: 0, strength: 0.75f);

            Texture2D cerakA   = EnsureAlbedo("Tex_Cerakote_HQ_A.png",   S, new Color(0.94f, 0.93f, 0.91f), 0.08f, brushed: false);
            Texture2D cerakMG  = EnsureMetallicGloss("Tex_Cerakote_HQ_MG.png", S, 0.18f, 0.36f, 0.14f, brushed: false);
            Texture2D cerakN   = EnsureNormal("Tex_Cerakote_HQ_N.png",   S, pattern: 1, strength: 0.65f);

            Texture2D gripMG   = EnsureMetallicGloss("Tex_Grip_HQ_MG.png", S, 0.06f, 0.24f, 0.10f, brushed: false);
            Texture2D gripN    = EnsureNormal("Tex_Grip_HQ_N.png",       S, pattern: 2, strength: 1.15f);

            return new MaterialPalette
            {
                ParkerizedSteel = CreatePbrMat("Mat_ParkerizedSteel", new Color(0.22f, 0.24f, 0.27f), metalA,  metalMG, metalN, 0.82f, 0.52f, 0.38f),
                BluedSteel      = CreatePbrMat("Mat_BluedSteel",      new Color(0.11f, 0.125f, 0.148f), metalA, metalMG, metalN, 0.90f, 0.64f, 0.30f),
                TitaniumChassis = CreatePbrMat("Mat_TitaniumChassis", new Color(0.35f, 0.38f, 0.42f), metalA,  metalMG, metalN, 0.82f, 0.60f, 0.36f),
                FdeCerakote     = CreatePbrMat("Mat_FdeCerakote",     new Color(0.48f, 0.41f, 0.30f), cerakA,  cerakMG, cerakN, 0.18f, 0.36f, 0.35f),
                TacticalPolymer = CreatePbrMat("Mat_TacticalPolymer", new Color(0.095f, 0.102f, 0.114f), cerakA, gripMG, cerakN, 0.08f, 0.32f, 0.40f),
                GripCheckered   = CreatePbrMat("Mat_GripCheckered",   new Color(0.075f, 0.080f, 0.090f), cerakA, gripMG, gripN,  0.05f, 0.26f, 0.60f),
                OdGreenPolymer  = CreatePbrMat("Mat_OdGreenPolymer",  new Color(0.20f, 0.25f, 0.15f), cerakA,  cerakMG, cerakN, 0.10f, 0.34f, 0.42f),
                BrassCase       = CreatePbrMat("Mat_BrassCase",       new Color(0.88f, 0.70f, 0.28f), metalA,  metalMG, metalN, 0.96f, 0.80f, 0.16f),
                CopperJacket    = CreatePbrMat("Mat_CopperJacket",    new Color(0.80f, 0.44f, 0.22f), metalA,  metalMG, metalN, 0.94f, 0.74f, 0.16f),
                ChromeRod       = CreatePbrMat("Mat_ChromeRod",       new Color(0.78f, 0.81f, 0.86f), metalA,  metalMG, metalN, 0.96f, 0.86f, 0.14f),
                ScopeLens       = CreatePbrMat("Mat_ScopeLens",       new Color(0.04f, 0.20f, 0.28f), null,    null,    null,   0.95f, 0.97f, 0.0f, new Color(0.02f, 0.14f, 0.20f)),
                DarkRecess      = CreatePbrMat("Mat_DarkRecess",      new Color(0.025f, 0.025f, 0.030f), null, null,    null,   0.10f, 0.12f, 0.0f),
                CarbonFouled    = CreatePbrMat("Mat_CarbonFouled",    new Color(0.045f, 0.042f, 0.040f), cerakA, null,  cerakN, 0.28f, 0.18f, 0.45f),
                WhiteMarking    = CreatePbrMat("Mat_WhiteMarking",    new Color(0.82f, 0.84f, 0.86f), null,    null,    null,   0.12f, 0.45f, 0.0f)
            };
        }

        private static Material CreatePbrMat(string name, Color color, Texture2D mainTex, Texture2D mgTex, Texture2D bumpTex, float metallic, float smoothness, float bumpScale, Color? emission = null)
        {
            string path = $"{MatRoot}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = Shader.Find("Standard");
            mat.SetColor("_Color", color);
            mat.SetTexture("_MainTex", mainTex);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Glossiness", smoothness);
            mat.SetFloat("_GlossMapScale", smoothness);
            if (mgTex != null)
            {
                mat.SetTexture("_MetallicGlossMap", mgTex);
                mat.EnableKeyword("_METALLICGLOSSMAP");
            }
            else
            {
                mat.SetTexture("_MetallicGlossMap", null);
                mat.DisableKeyword("_METALLICGLOSSMAP");
            }
            if (bumpTex != null)
            {
                mat.SetTexture("_BumpMap", bumpTex);
                mat.SetFloat("_BumpScale", bumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }
            else
            {
                mat.SetTexture("_BumpMap", null);
                mat.DisableKeyword("_NORMALMAP");
            }
            if (emission.HasValue)
            {
                mat.SetColor("_EmissionColor", emission.Value);
                mat.EnableKeyword("_EMISSION");
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D EnsureAlbedo(string fileName, int size, Color baseCol, float variance, bool brushed)
        {
            string assetPath = $"{TexRoot}/{fileName}";
            string fullPath = Path.GetFullPath(assetPath);
            if (!File.Exists(fullPath))
            {
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGB24, false);
                Color[] px = new Color[size * size];
                for (int y = 0; y < size; y++)
                {
                    float rowStreak = brushed ? (Mathf.PerlinNoise(0.3f, y * 0.14f) - 0.5f) * variance * 1.1f : 0f;
                    for (int x = 0; x < size; x++)
                    {
                        float fine = Mathf.PerlinNoise(x * (brushed ? 0.015f : 0.14f), y * (brushed ? 0.22f : 0.14f)) - 0.5f;
                        float smudge = Mathf.PerlinNoise(x * 0.012f + 11.4f, y * 0.012f + 4.7f) - 0.5f;
                        float d = rowStreak + fine * variance * 0.8f + smudge * variance * 0.9f;
                        px[y * size + x] = new Color(
                            Mathf.Clamp01(baseCol.r + d),
                            Mathf.Clamp01(baseCol.g + d),
                            Mathf.Clamp01(baseCol.b + d), 1f);
                    }
                }
                tex.SetPixels(px);
                tex.Apply();
                File.WriteAllBytes(fullPath, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        /// <summary>
        /// Unity Standard Shader MetallicGlossMap: R = Metallic, A = Smoothness (oil sheen & micro-wear variation!).
        /// </summary>
        private static Texture2D EnsureMetallicGloss(string fileName, int size, float baseMetal, float baseSmooth, float smoothVar, bool brushed)
        {
            string assetPath = $"{TexRoot}/{fileName}";
            string fullPath = Path.GetFullPath(assetPath);
            if (!File.Exists(fullPath))
            {
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                Color[] px = new Color[size * size];
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        // Macro oil-sheen patches + micro directional scratches
                        float oilPatch = Mathf.PerlinNoise(x * 0.008f + 3.1f, y * 0.008f + 8.9f) - 0.5f;
                        float micro = Mathf.PerlinNoise(x * (brushed ? 0.018f : 0.16f) + 21f, y * (brushed ? 0.24f : 0.16f)) - 0.5f;
                        float m = Mathf.Clamp01(baseMetal + micro * 0.08f);
                        float s = Mathf.Clamp01(baseSmooth + oilPatch * smoothVar * 1.4f + micro * smoothVar * 0.7f);
                        px[y * size + x] = new Color(m, m, m, s);
                    }
                }
                tex.SetPixels(px);
                tex.Apply();
                File.WriteAllBytes(fullPath, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

                TextureImporter ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (ti != null)
                {
                    ti.sRGBTexture = false;
                    ti.alphaIsTransparency = false;
                    ti.wrapMode = TextureWrapMode.Repeat;
                    ti.SaveAndReimport();
                }
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static Texture2D EnsureNormal(string fileName, int size, int pattern, float strength)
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
                        float v;
                        if (pattern == 0)
                            v = Mathf.PerlinNoise(x * 0.014f, y * 0.26f) * 0.65f + Mathf.PerlinNoise(x * 0.09f, y * 0.09f) * 0.35f;
                        else if (pattern == 1)
                            v = Mathf.PerlinNoise(x * 0.24f, y * 0.24f) * 0.60f + Mathf.PerlinNoise(x * 0.58f, y * 0.58f) * 0.40f;
                        else
                        {
                            float u = (x + y) * 0.34f;
                            float w = (x - y) * 0.34f;
                            v = Mathf.Abs(Mathf.Sin(u)) * Mathf.Abs(Mathf.Sin(w));
                        }
                        h[y * size + x] = v;
                    }
                }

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
                tex.SetPixels(px);
                tex.Apply();
                File.WriteAllBytes(fullPath, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

                TextureImporter ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (ti != null)
                {
                    ti.textureType = TextureImporterType.NormalMap;
                    ti.wrapMode = TextureWrapMode.Repeat;
                    ti.SaveAndReimport();
                }
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        // =========================================================================
        // STUDIO SOFTBOX HDRI REFLECTION CUBEMAP (Makes PBR Metal Gleam Realistically!)
        // =========================================================================
        private static Cubemap BuildStudioSoftboxCubemap()
        {
            const int S = 128;
            Cubemap cube = new Cubemap(S, TextureFormat.RGBAHalf, true);

            CubemapFace[] faces =
            {
                CubemapFace.PositiveX, CubemapFace.NegativeX,
                CubemapFace.PositiveY, CubemapFace.NegativeY,
                CubemapFace.PositiveZ, CubemapFace.NegativeZ
            };

            foreach (CubemapFace face in faces)
            {
                Color[] px = new Color[S * S];
                for (int y = 0; y < S; y++)
                {
                    for (int x = 0; x < S; x++)
                    {
                        float u = (x + 0.5f) / S * 2f - 1f;
                        float v = 1f - (y + 0.5f) / S * 2f;
                        Vector3 d = FaceUVToDir(face, u, v).normalized;

                        // Dark armory room base gradient
                        float elev = d.y * 0.5f + 0.5f;
                        Color col = Color.Lerp(new Color(0.05f, 0.06f, 0.08f), new Color(0.18f, 0.22f, 0.28f), elev);

                        // Overhead main linear softbox light strip (creates crisp specular gleam along barrel & top rail!)
                        if (d.y > 0.55f && Mathf.Abs(d.x) < 0.45f)
                        {
                            float w = Mathf.SmoothStep(0.55f, 0.78f, d.y) * (1f - Mathf.SmoothStep(0.22f, 0.45f, Mathf.Abs(d.x)));
                            col += new Color(2.6f, 2.55f, 2.45f) * w;
                        }
                        // Warm Key Softbox on front-upper sides
                        float keyDotR = Vector3.Dot(d, new Vector3( 0.72f, 0.52f, 0.45f).normalized);
                        float keyDotL = Vector3.Dot(d, new Vector3(-0.72f, 0.52f, 0.45f).normalized);
                        col += new Color(2.2f, 2.0f, 1.75f) * Mathf.Pow(Mathf.Clamp01(keyDotR), 10f);
                        col += new Color(1.6f, 1.8f, 2.2f)  * Mathf.Pow(Mathf.Clamp01(keyDotL), 10f);

                        // Cool Tactical Rim Strip behind gun
                        float rimDot = Vector3.Dot(d, new Vector3(0.0f, 0.45f, -0.89f).normalized);
                        col += new Color(1.3f, 1.7f, 2.3f) * Mathf.Pow(Mathf.Clamp01(rimDot), 8f);

                        col.a = 1f;
                        px[y * S + x] = col;
                    }
                }
                cube.SetPixels(px, face);
            }
            cube.Apply(true);
            return cube;
        }

        private static Vector3 FaceUVToDir(CubemapFace face, float u, float v)
        {
            switch (face)
            {
                case CubemapFace.PositiveX: return new Vector3( 1f,  v, -u);
                case CubemapFace.NegativeX: return new Vector3(-1f,  v,  u);
                case CubemapFace.PositiveY: return new Vector3( u,  1f, -v);
                case CubemapFace.NegativeY: return new Vector3( u, -1f,  v);
                case CubemapFace.PositiveZ: return new Vector3( u,  v,  1f);
                default:                    return new Vector3(-u,  v, -1f);
            }
        }

        // =========================================================================
        // AAA STUDIO RENDERER (HDR Softbox Reflections + Soft Shadows + Filmic Tone)
        // =========================================================================
        private static void RenderWeaponSheet(GameObject weaponPrefab, Cubemap studioEnv, string outPngPath, float heroDistScale, bool flipHeroLeft)
        {
            const int W = 1920, H = 1080;
            const int MainH = 680;
            const int SubH = H - MainH;
            const int SubW = W / 2;

            GameObject rig = new GameObject("__TempWeaponStudioRig__");
            rig.transform.position = new Vector3(0f, -600f, 0f);

            GameObject gun = (GameObject)PrefabUtility.InstantiatePrefab(weaponPrefab);
            gun.transform.SetParent(rig.transform, false);
            gun.transform.localPosition = Vector3.zero;
            gun.transform.localRotation = Quaternion.identity;

            Bounds b = ComputeBounds(gun);
            Vector3 center = b.center;
            float maxExtent = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            Debug.Log($"[RealWeaponModelGenerator] Rendering {weaponPrefab.name}: bounds center={center}, size={b.size}");

            // Seamless dark matte studio infinity floor catching grounded soft shadows (fades smoothly via studio fog!)
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.SetParent(rig.transform, false);
            floor.transform.position = new Vector3(center.x, b.min.y - 0.032f, center.z);
            floor.transform.localScale = new Vector3(25f, 1f, 25f);
            Material floorMat = new Material(Shader.Find("Standard"));
            floorMat.SetColor("_Color", new Color(0.065f, 0.075f, 0.095f));
            floorMat.SetFloat("_Metallic", 0.18f);
            floorMat.SetFloat("_Glossiness", 0.30f);
            floor.GetComponent<MeshRenderer>().sharedMaterial = floorMat;

            // 4-Point Studio Lighting with REAL Soft Shadows on Key Light + crisp fill so dark steel details pop!
            float keySide = flipHeroLeft ? -1.8f : 1.8f;
            CreateStudioLight(rig.transform, "KeyLight",  new Vector3( keySide,  2.4f,  1.2f), center, new Color(1.00f, 0.96f, 0.91f), 1.50f, castShadows: true);
            CreateStudioLight(rig.transform, "FillLight", new Vector3(-keySide,  1.3f,  1.1f), center, new Color(0.78f, 0.88f, 1.00f), 1.02f, castShadows: false);
            CreateStudioLight(rig.transform, "RimLight",  new Vector3( keySide * 0.2f, 1.6f, -2.3f), center, new Color(0.86f, 0.94f, 1.00f), 1.45f, castShadows: false);
            CreateStudioLight(rig.transform, "UnderFill", new Vector3( 0.0f, -1.6f,  0.4f), center, new Color(0.55f, 0.62f, 0.72f), 0.45f, castShadows: false);

            GameObject camGo = new GameObject("StudioCam");
            camGo.transform.SetParent(rig.transform, false);
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.fieldOfView = 23f;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 40f;
            cam.allowMSAA = true;
            cam.allowHDR = true;

            // Save & inject Studio Softbox HDRI Reflection Cubemap + Seamless Infinity Studio Fog!
            Color prevAmb = RenderSettings.ambientLight;
            UnityEngine.Rendering.AmbientMode prevAmbMode = RenderSettings.ambientMode;
            UnityEngine.Rendering.DefaultReflectionMode prevRefMode = RenderSettings.defaultReflectionMode;
            Texture prevCustomRef = RenderSettings.customReflectionTexture;
            float prevRefInt = RenderSettings.reflectionIntensity;
            bool prevFog = RenderSettings.fog;
            FogMode prevFogMode = RenderSettings.fogMode;
            Color prevFogColor = RenderSettings.fogColor;
            float prevFogStart = RenderSettings.fogStartDistance;
            float prevFogEnd = RenderSettings.fogEndDistance;

            Color bgHero = new Color(0.068f, 0.080f, 0.104f);
            Color bgSub  = new Color(0.056f, 0.066f, 0.088f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.22f, 0.25f, 0.30f, 1f);
            RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = studioEnv;
            RenderSettings.reflectionIntensity = 1.45f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 2.6f;
            RenderSettings.fogEndDistance = 8.5f;

            // Render 3 crisp views
            RenderSettings.fogColor = bgHero;
            float heroX = flipHeroLeft ? -1.26f : 1.26f;
            Vector3 heroOffset = new Vector3(heroX, 0.26f, 0.48f).normalized * (maxExtent * 1.40f * heroDistScale);
            Texture2D texHero = RenderView(cam, center + heroOffset, center + new Vector3(0f, -0.008f, 0f), W, MainH, bgHero);

            RenderSettings.fogColor = bgSub;
            float oppX = flipHeroLeft ? 1.40f : -1.40f;
            Vector3 oppOffset = new Vector3(oppX, 0.12f, 0.04f).normalized * (maxExtent * 1.46f * heroDistScale);
            Texture2D texLeft = RenderView(cam, center + oppOffset, center, SubW, SubH, bgSub);

            Vector3 fpsOffset = new Vector3(0.42f, 0.26f, -1.16f).normalized * (maxExtent * 1.15f * heroDistScale);
            Texture2D texFps = RenderView(cam, center + fpsOffset, center + new Vector3(0f, 0.015f, 0.05f), SubW, SubH, bgSub);

            // Restore scene RenderSettings cleanly
            RenderSettings.ambientMode = prevAmbMode;
            RenderSettings.ambientLight = prevAmb;
            RenderSettings.defaultReflectionMode = prevRefMode;
            RenderSettings.customReflectionTexture = prevCustomRef;
            RenderSettings.reflectionIntensity = prevRefInt;
            RenderSettings.fog = prevFog;
            RenderSettings.fogMode = prevFogMode;
            RenderSettings.fogColor = prevFogColor;
            RenderSettings.fogStartDistance = prevFogStart;
            RenderSettings.fogEndDistance = prevFogEnd;

            // Composite with subtle studio radial vignette & ACES filmic contrast punch!
            Texture2D sheet = new Texture2D(W, H, TextureFormat.RGB24, false);
            Color[] finalPx = new Color[W * H];
            Color[] heroPx = ApplyStudioGrade(texHero.GetPixels(), W, MainH);
            Color[] leftPx = ApplyStudioGrade(texLeft.GetPixels(), SubW, SubH);
            Color[] fpsPx  = ApplyStudioGrade(texFps.GetPixels(),  SubW, SubH);

            for (int y = 0; y < SubH; y++)
            {
                Array.Copy(leftPx, y * SubW, finalPx, y * W, SubW);
                Array.Copy(fpsPx,  y * SubW, finalPx, y * W + SubW, SubW);
            }
            for (int y = 0; y < MainH; y++)
                Array.Copy(heroPx, y * W, finalPx, (SubH + y) * W, W);

            Color div = new Color(0.18f, 0.23f, 0.30f, 1f);
            for (int x = 0; x < W; x++)
                for (int t = -1; t <= 1; t++)
                    finalPx[(SubH + t) * W + x] = div;
            for (int y = 0; y < SubH; y++)
                for (int t = -1; t <= 1; t++)
                    finalPx[y * W + (SubW + t)] = div;

            sheet.SetPixels(finalPx);
            sheet.Apply();
            File.WriteAllBytes(outPngPath, sheet.EncodeToPNG());

            UnityEngine.Object.DestroyImmediate(floorMat);
            UnityEngine.Object.DestroyImmediate(texHero);
            UnityEngine.Object.DestroyImmediate(texLeft);
            UnityEngine.Object.DestroyImmediate(texFps);
            UnityEngine.Object.DestroyImmediate(sheet);
            UnityEngine.Object.DestroyImmediate(rig);
        }

        private static Color[] ApplyStudioGrade(Color[] src, int w, int h)
        {
            Color[] dst = new Color[src.Length];
            for (int y = 0; y < h; y++)
            {
                float ny = (y / (float)h) * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float nx = (x / (float)w) * 2f - 1f;
                    float vig = 1f - Mathf.Clamp01((nx * nx * 0.32f + ny * ny * 0.45f) * 0.38f);
                    Color c = src[y * w + x];
                    // Gentle ACES-like filmic S-curve + vignette for realistic studio photography feel
                    c.r = AcesApprox(c.r * 1.12f) * vig;
                    c.g = AcesApprox(c.g * 1.12f) * vig;
                    c.b = AcesApprox(c.b * 1.12f) * vig;
                    c.a = 1f;
                    dst[y * w + x] = c;
                }
            }
            return dst;
        }

        private static float AcesApprox(float x)
        {
            x = Mathf.Max(0f, x);
            return Mathf.Clamp01((x * (2.51f * x + 0.03f)) / (x * (2.43f * x + 0.59f) + 0.14f));
        }

        private static Texture2D RenderView(Camera cam, Vector3 camPos, Vector3 lookTarget, int w, int h, Color bg)
        {
            cam.backgroundColor = bg;
            cam.transform.position = camPos;
            cam.transform.LookAt(lookTarget, Vector3.up);

            RenderTexture rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf) { antiAliasing = 8 };
            RenderTexture prev = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;

            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBAHalf, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();

            cam.targetTexture = null;
            RenderTexture.active = prev;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            return tex;
        }

        private static void CreateStudioLight(Transform parent, string name, Vector3 localPos, Vector3 target, Color col, float intensity, bool castShadows)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.LookAt(target, Vector3.up);
            Light l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = col;
            l.intensity = intensity;
            if (castShadows)
            {
                l.shadows = LightShadows.Soft;
                l.shadowStrength = 0.72f;
                l.shadowBias = 0.004f;
                l.shadowNormalBias = 0.06f;
                l.shadowResolution = UnityEngine.Rendering.LightShadowResolution.VeryHigh;
            }
            else
            {
                l.shadows = LightShadows.None;
            }
        }

        private static Bounds ComputeBounds(GameObject root)
        {
            Renderer[] rends = root.GetComponentsInChildren<Renderer>();
            Bounds b = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
            return b;
        }
    }
}
