using System;
using UnityEngine;

namespace AugmentedFPS.Combat
{
    public class HealthComponent : MonoBehaviour
    {
        [SerializeField] private float maxHealth = 200f;
        public float MaxHealth => maxHealth;

        public void SetMaxHealth(float value)
        {
            maxHealth = Mathf.Max(1f, value);
            CurrentHealth = maxHealth;
        }
        public float CurrentHealth { get; private set; }
        public bool IsAlive => CurrentHealth > 0f;
        public bool isPlayer;

        public event Action<float, float> OnHealthChanged;
        public event Action<float, Vector3, bool> OnDamaged;
        public event Action<HealthComponent> OnDied;

        private void Awake()
        {
            CurrentHealth = maxHealth;
        }

        public void ResetHealth()
        {
            CurrentHealth = maxHealth;
            OnHealthChanged?.Invoke(CurrentHealth, maxHealth);
        }

        public bool TakeDamage(float amount, Vector3 hitDirection, bool isHeadshot)
        {
            if (!IsAlive || amount <= 0f) return false;

            CurrentHealth = Mathf.Max(0f, CurrentHealth - amount);
            OnHealthChanged?.Invoke(CurrentHealth, maxHealth);
            OnDamaged?.Invoke(amount, hitDirection, isHeadshot);

            if (CurrentHealth <= 0f)
            {
                OnDied?.Invoke(this);
                return true;
            }
            return false;
        }

        public void Heal(float amount)
        {
            if (!IsAlive || amount <= 0f) return;
            CurrentHealth = Mathf.Min(maxHealth, CurrentHealth + amount);
            OnHealthChanged?.Invoke(CurrentHealth, maxHealth);
        }
    }
}
