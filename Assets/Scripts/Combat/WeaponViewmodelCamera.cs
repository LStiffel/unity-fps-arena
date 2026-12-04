using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace MyFPS.Weapons
{
    /// <summary>
    /// Stops the weapon clipping into walls by drawing it with a dedicated URP overlay camera.
    /// The overlay clears depth, so the viewmodel always renders on top of the world.
    /// Attach to the weapon root (same GameObject as WeaponController).
    /// </summary>
    public class WeaponViewmodelCamera : MonoBehaviour
    {
        [SerializeField] private Camera _mainCamera;
        [SerializeField] private string _viewmodelLayerName = "Weapon";
        [SerializeField] private float _nearClip = 0.01f;   // small so the gun isn't cut when it sways close to the lens

        private Camera _viewmodelCamera;
        private int _viewmodelLayer;

        private void Awake()
        {
            if (_mainCamera == null)
                _mainCamera = GetComponentInParent<Camera>();

            _viewmodelLayer = LayerMask.NameToLayer(_viewmodelLayerName);
            if (_viewmodelLayer < 0)
            {
                Debug.LogError($"[WeaponViewmodelCamera] Layer '{_viewmodelLayerName}' doesn't exist — add it in Project Settings > Tags and Layers.", this);
                enabled = false;
                return;
            }

            CreateViewmodelCamera();
        }

        private void Start()
        {
            // In Start so children spawned in Awake (muzzle flash) get the layer too
            SetLayerRecursively(transform, _viewmodelLayer);
        }

        private void LateUpdate()
        {
            // Match FOV (kick + ADS) so the sight picture stays aligned with the world
            _viewmodelCamera.fieldOfView = _mainCamera.fieldOfView;
        }

        private void CreateViewmodelCamera()
        {
            var go = new GameObject("ViewmodelCamera");
            go.transform.SetParent(_mainCamera.transform, false);

            _viewmodelCamera = go.AddComponent<Camera>();
            _viewmodelCamera.cullingMask = 1 << _viewmodelLayer;
            _viewmodelCamera.nearClipPlane = _nearClip;
            _viewmodelCamera.farClipPlane = 10f;
            _viewmodelCamera.fieldOfView = _mainCamera.fieldOfView;

            var overlayData = _viewmodelCamera.GetUniversalAdditionalCameraData();
            overlayData.renderType = CameraRenderType.Overlay;
            overlayData.renderShadows = false;  // no self-shadow artifacts; the world doesn't see the gun anyway

            _mainCamera.cullingMask &= ~(1 << _viewmodelLayer);
            _mainCamera.GetUniversalAdditionalCameraData().cameraStack.Add(_viewmodelCamera);
        }

        private static void SetLayerRecursively(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            foreach (Transform child in t)
                SetLayerRecursively(child, layer);
        }

        private void OnDestroy()
        {
            if (_viewmodelCamera == null || _mainCamera == null) return;
            _mainCamera.GetUniversalAdditionalCameraData().cameraStack.Remove(_viewmodelCamera);
            Destroy(_viewmodelCamera.gameObject);
        }
    }
}
