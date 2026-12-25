using UnityEngine;
using AugmentedFPS.Combat;
using AugmentedFPS.Core;

namespace AugmentedFPS.UI
{
    /// <summary>
    /// Interactive 3D Gunsmith Turntable stage: displays the selected weapon with live
    /// optic attachment/detachment and supports mouse-drag 360-degree inspection.
    /// </summary>
    public class GunsmithPreview : MonoBehaviour
    {
        public Camera previewCamera;
        public Transform weaponPedestal;
        public WeaponController referenceWeaponController;

        private GameObject currentPreviewObj;
        private float yawAngle = 140f;
        private float pitchAngle = 8f;
        private bool isDragging;
        private Vector3 lastMousePos;

        public void SetActive(bool active)
        {
            if (previewCamera != null)
                previewCamera.gameObject.SetActive(active);
            if (!active) isDragging = false;
        }

        public void ShowWeapon(WeaponData weapon, OpticType optic)
        {
            if (weaponPedestal == null || weapon == null) return;

            if (currentPreviewObj != null)
            {
                currentPreviewObj.transform.SetParent(null, false);
                Destroy(currentPreviewObj);
            }

            if (referenceWeaponController != null)
            {
                currentPreviewObj = referenceWeaponController.BuildStandalonePreview(weaponPedestal, weapon, optic);
                if (currentPreviewObj != null)
                {
                    currentPreviewObj.transform.localPosition = Vector3.zero;
                    currentPreviewObj.transform.localRotation = Quaternion.identity;
                    float targetLen = weapon.customGunPrefab != null ? weapon.customGunTargetLength : 0.72f;
                    float previewScale = Mathf.Clamp(0.84f / Mathf.Max(0.45f, targetLen), 0.88f, 1.35f);
                    currentPreviewObj.transform.localScale = Vector3.one * previewScale;
                }
            }
        }

        private void Update()
        {
            if (previewCamera == null || !previewCamera.gameObject.activeInHierarchy || weaponPedestal == null)
                return;

            // Allow left-mouse drag in the central viewport area to rotate the 3D gun smoothly
            if (Input.GetMouseButtonDown(0))
            {
                float normX = Input.mousePosition.x / Mathf.Max(1f, Screen.width);
                if (normX > 0.24f && normX < 0.72f)
                {
                    isDragging = true;
                    lastMousePos = Input.mousePosition;
                }
            }
            if (Input.GetMouseButtonUp(0))
            {
                isDragging = false;
            }

            if (isDragging)
            {
                Vector3 delta = Input.mousePosition - lastMousePos;
                lastMousePos = Input.mousePosition;
                yawAngle -= delta.x * 0.45f;
                pitchAngle = Mathf.Clamp(pitchAngle + delta.y * 0.25f, -25f, 35f);
            }
            else
            {
                yawAngle += Time.unscaledDeltaTime * 16f;
                pitchAngle = Mathf.Lerp(pitchAngle, 7f, Time.unscaledDeltaTime * 3f);
            }

            weaponPedestal.localRotation = Quaternion.Euler(pitchAngle, yawAngle, 0f);
        }
    }
}
