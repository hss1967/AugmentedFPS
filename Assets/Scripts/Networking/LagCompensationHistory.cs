using System.Collections.Generic;
using UnityEngine;

namespace AugmentedFPS.Networking
{
    /// <summary>
    /// Lightweight 60Hz tick-history ring buffer for server-side Lag Compensation (hitbox rollback).
    /// Records each player's authoritative (tick, position, rotation) so the server can rewind
    /// remote hitboxes to the shooter's exact perception tick during BallisticsEngine raycasts.
    /// </summary>
    public class LagCompensationHistory : MonoBehaviour
    {
        private struct PoseSample
        {
            public uint Tick;
            public Vector3 Position;
            public Quaternion Rotation;
            public bool Valid;
        }

        private const int BufferSize = 64; // ~1.06 seconds at 60Hz tick rate
        private static readonly List<LagCompensationHistory> ActiveInstances = new List<LagCompensationHistory>();

        private readonly PoseSample[] samples = new PoseSample[BufferSize];
        private CharacterController cc;

        // Saved live state during temporary rollback
        private Vector3 savedPos;
        private Quaternion savedRot;
        private bool isRolledBack;

        private void OnEnable()
        {
            cc = GetComponent<CharacterController>();
            if (!ActiveInstances.Contains(this))
                ActiveInstances.Add(this);
        }

        private void OnDisable()
        {
            ActiveInstances.Remove(this);
        }

        public void RecordTick(uint tick)
        {
            int idx = (int)(tick % BufferSize);
            samples[idx] = new PoseSample
            {
                Tick = tick,
                Position = transform.position,
                Rotation = transform.rotation,
                Valid = true
            };
        }

        public void ClearHistory()
        {
            for (int i = 0; i < BufferSize; i++)
                samples[i].Valid = false;
        }

        public static void RollbackAllExcept(LagCompensationHistory shooter, uint targetTick)
        {
            bool anyChanged = false;
            for (int i = 0; i < ActiveInstances.Count; i++)
            {
                LagCompensationHistory inst = ActiveInstances[i];
                if (inst == null || inst == shooter || !inst.gameObject.activeInHierarchy) continue;

                if (inst.TryFindClosestPose(targetTick, out PoseSample best))
                {
                    inst.savedPos = inst.transform.position;
                    inst.savedRot = inst.transform.rotation;
                    bool hadCc = inst.cc != null && inst.cc.enabled;
                    if (hadCc) inst.cc.enabled = false;
                    inst.transform.SetPositionAndRotation(best.Position, best.Rotation);
                    if (hadCc) inst.cc.enabled = true;
                    inst.isRolledBack = true;
                    anyChanged = true;
                }
            }

            if (anyChanged)
                Physics.SyncTransforms();
        }

        public static void RestoreAll()
        {
            bool anyRestored = false;
            for (int i = 0; i < ActiveInstances.Count; i++)
            {
                LagCompensationHistory inst = ActiveInstances[i];
                if (inst == null || !inst.isRolledBack) continue;

                bool hadCc = inst.cc != null && inst.cc.enabled;
                if (hadCc) inst.cc.enabled = false;
                inst.transform.SetPositionAndRotation(inst.savedPos, inst.savedRot);
                if (hadCc) inst.cc.enabled = true;
                inst.isRolledBack = false;
                anyRestored = true;
            }

            if (anyRestored)
                Physics.SyncTransforms();
        }

        private bool TryFindClosestPose(uint targetTick, out PoseSample closest)
        {
            closest = default;
            uint bestDiff = uint.MaxValue;
            bool found = false;

            for (int i = 0; i < BufferSize; i++)
            {
                if (!samples[i].Valid) continue;
                uint diff = samples[i].Tick >= targetTick
                    ? samples[i].Tick - targetTick
                    : targetTick - samples[i].Tick;

                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    closest = samples[i];
                    found = true;
                }
            }

            // Reject extreme stale rollback requests (> 45 ticks / ~0.75s)
            return found && bestDiff <= 45;
        }
    }
}
