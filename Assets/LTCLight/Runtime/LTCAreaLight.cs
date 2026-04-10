using UnityEngine;

namespace LTCLightMinimal
{
    [ExecuteInEditMode]
    public sealed class LTCAreaLight : MonoBehaviour
    {
        public Vector2 Size = new Vector2(1.0f, 1.0f);
        public float Range = 5.0f;
        public Color Color = Color.white;
        public float Intensity = 1.0f;
        public bool DoubleSided;
        public bool Diffuse = true;
        public bool Specular = true;

        public Shader VolumeShader;

        public GameObject _volumeObject;
        public MeshRenderer _volumeRenderer;
        public MaterialPropertyBlock _mpb;
        public Material _materialInstance;

        private static readonly int PropV0 = Shader.PropertyToID("_LTC_V0");
        private static readonly int PropV1 = Shader.PropertyToID("_LTC_V1");
        private static readonly int PropV2 = Shader.PropertyToID("_LTC_V2");
        private static readonly int PropV3 = Shader.PropertyToID("_LTC_V3");
        private static readonly int PropLightColorIntensity = Shader.PropertyToID("_LTC_LightColorIntensity");
        private static readonly int PropParams = Shader.PropertyToID("_LTC_Params");

        private void OnEnable()
        {
            EnsureVolume();
            UpdateVolumeTransform();
            UpdateMaterialProperties();
        }

        private void OnDisable()
        {
            if (_materialInstance != null)
            {
                DestroyImmediate(_materialInstance);
                _materialInstance = null;
            }

            if (_volumeObject != null)
            {
                DestroyImmediate(_volumeObject);
                _volumeObject = null;
                _volumeRenderer = null;
            }
        }

        private void LateUpdate()
        {
            EnsureVolume();
            UpdateVolumeTransform();
            UpdateMaterialProperties();
        }

        private void OnValidate()
        {
            if (Range < 0.01f) Range = 0.01f;
            if (Size.x < 0.0f) Size.x = 0.0f;
            if (Size.y < 0.0f) Size.y = 0.0f;
        }

        private void EnsureVolume()
        {
            if (_mpb == null) _mpb = new MaterialPropertyBlock();

            if (_volumeObject == null)
            {
                _volumeObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                _volumeObject.name = "LTCAreaLightVolume";
                _volumeObject.transform.SetParent(transform, false);
                _volumeObject.transform.localPosition = Vector3.zero;
                _volumeObject.transform.localRotation = Quaternion.identity;

                var collider = _volumeObject.GetComponent<Collider>();
                if (collider != null) DestroyImmediate(collider);

                _volumeRenderer = _volumeObject.GetComponent<MeshRenderer>();
                _volumeRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _volumeRenderer.receiveShadows = false;
                _volumeRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                _volumeRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                _volumeRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            }

            if (_volumeRenderer != null && _materialInstance == null)
            {
                if (VolumeShader == null) VolumeShader = Shader.Find("LTCLightMinimal/Area Light Volume");
                if (VolumeShader != null) _materialInstance = new Material(VolumeShader);
                if (_materialInstance != null) _volumeRenderer.sharedMaterial = _materialInstance;
            }
        }

        private void UpdateVolumeTransform()
        {
            if (_volumeObject == null) return;

            var diameter = Range * 2.0f;
            _volumeObject.transform.localScale = new Vector3(diameter, diameter, diameter);
        }

        private void UpdateMaterialProperties()
        {
            if (_volumeRenderer == null) return;

            var halfW = Size.x * 0.5f;
            var halfH = Size.y * 0.5f;

            var c = transform.position;
            var r = transform.right * halfW;
            var u = transform.up * halfH;

            var v0 = c - r - u; // bottom-left
            var v1 = c - r + u; // top-left
            var v2 = c + r - u; // bottom-right
            var v3 = c + r + u; // top-right

            _mpb.Clear();
            _mpb.SetVector(PropV0, new Vector4(v0.x, v0.y, v0.z, 1.0f));
            _mpb.SetVector(PropV1, new Vector4(v1.x, v1.y, v1.z, 1.0f));
            _mpb.SetVector(PropV2, new Vector4(v2.x, v2.y, v2.z, 1.0f));
            _mpb.SetVector(PropV3, new Vector4(v3.x, v3.y, v3.z, 1.0f));
            _mpb.SetVector(PropLightColorIntensity, new Vector4(Color.r, Color.g, Color.b, Intensity));
            _mpb.SetVector(PropParams, new Vector4(Range, DoubleSided ? 1.0f : 0.0f, Diffuse ? 1.0f : 0.0f, Specular ? 1.0f : 0.0f));

            _volumeRenderer.SetPropertyBlock(_mpb);
        }
    }
}
