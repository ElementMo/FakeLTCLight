using UnityEngine;
using UnityEngine.Serialization;

namespace LTCLightMinimal
{
    [ExecuteInEditMode]
    public sealed class LTCAreaLight : MonoBehaviour
    {
        private const int MaxSampleCount = 2;
        private const float MinRange = 0.01f;

        public Vector2 Size = new Vector2(1.0f, 1.0f);
        public float Range = 5.0f;
        public Color Color = Color.white;
        public float Intensity = 1.0f;
        public bool DoubleSided;
        public bool Diffuse = true;
        public bool Specular = true;
        public bool UseEmissionTexture = true;
        public Texture2D EmissionTexture;
        public Vector2 TextureScale = Vector2.one;
        public Vector2 TextureOffset = Vector2.zero;
        public Texture2D LutMat;
        public Texture2D LutMag;
        [FormerlySerializedAs("SampleCountX")]
        [SerializeField] private int _sampleCountX = 2;
        [FormerlySerializedAs("SampleCountY")]
        [SerializeField] private int _sampleCountY = 2;

        public int SampleCountX
        {
            get => _sampleCountX;
            set => _sampleCountX = Mathf.Clamp(value, 1, MaxSampleCount);
        }

        public int SampleCountY
        {
            get => _sampleCountY;
            set => _sampleCountY = Mathf.Clamp(value, 1, MaxSampleCount);
        }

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
        private static readonly int PropEmissionTex = Shader.PropertyToID("_LTC_EmissionTex");
        private static readonly int PropEmissionTexST = Shader.PropertyToID("_LTC_EmissionTex_ST");
        private static readonly int PropTextureParams = Shader.PropertyToID("_LTC_TextureParams");
        private static readonly int PropLut1 = Shader.PropertyToID("_Udon_LTCGI_lut1");
        private static readonly int PropLut2 = Shader.PropertyToID("_Udon_LTCGI_lut2");

        #if UNITY_EDITOR
        private static Texture2D _cachedLutMat;
        private static Texture2D _cachedLutMag;
        #endif

        private void Reset()
        {
            ClampSerializedValues();
            TryAutoAssignLuts();
        }

        private void OnEnable()
        {
            ClampSerializedValues();
            TryAutoAssignLuts();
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
            if (Range < MinRange) Range = MinRange;
            if (Size.x < 0.0f) Size.x = 0.0f;
            if (Size.y < 0.0f) Size.y = 0.0f;
            ClampSerializedValues();
            TryAutoAssignLuts();
        }

        private void ClampSerializedValues()
        {
            SampleCountX = _sampleCountX;
            SampleCountY = _sampleCountY;
        }

        private void TryAutoAssignLuts()
        {
            #if UNITY_EDITOR
            if (LutMat != null && LutMag != null) return;

            if (_cachedLutMat == null) _cachedLutMat = FindLutAsset("ltc_mat_hdr");
            if (_cachedLutMag == null) _cachedLutMag = FindLutAsset("ltc_mag_hdr");

            if (LutMat == null) LutMat = _cachedLutMat;
            if (LutMag == null) LutMag = _cachedLutMag;
            #endif
        }

        #if UNITY_EDITOR
        private static Texture2D FindLutAsset(string nameNoExt)
        {
            var guids = UnityEditor.AssetDatabase.FindAssets(nameNoExt + " t:Texture2D", new[] { "Assets/LTCLight/Shaders" });
            if (guids == null || guids.Length <= 0) return null;

            for (var i = 0; i < guids.Length; i++)
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path)) continue;
                if (!path.EndsWith(".exr")) continue;
                if (System.IO.Path.GetFileNameWithoutExtension(path) != nameNoExt) continue;
                return UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }

            return UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(UnityEditor.AssetDatabase.GUIDToAssetPath(guids[0]));
        }
        #endif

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

        public void GetLightGeometry(
            out Vector3 center,
            out Vector3 rightAxis,
            out Vector3 upAxis,
            out Vector3 normal,
            out Vector3 v0,
            out Vector3 v1,
            out Vector3 v2,
            out Vector3 v3)
        {
            var halfW = Size.x * 0.5f;
            var halfH = Size.y * 0.5f;

            center = transform.position;
            rightAxis = transform.right * halfW;
            upAxis = transform.up * halfH;
            normal = transform.forward;

            v0 = center - rightAxis - upAxis; // bottom-left
            v1 = center - rightAxis + upAxis; // top-left
            v2 = center + rightAxis - upAxis; // bottom-right
            v3 = center + rightAxis + upAxis; // top-right
        }

        private void OnDrawGizmos()
        {
            GetLightGeometry(out var center, out _, out _, out var normal, out var v0, out var v1, out var v2, out var v3);

            var surfaceColor = UnityEngine.Color.Lerp(Color, UnityEngine.Color.white, 0.35f);
            surfaceColor.a = 1.0f;
            Gizmos.color = surfaceColor;
            Gizmos.DrawLine(v0, v1);
            Gizmos.DrawLine(v1, v3);
            Gizmos.DrawLine(v3, v2);
            Gizmos.DrawLine(v2, v0);

            var normalLength = Mathf.Max(0.25f, Mathf.Min(Range, Mathf.Max(Size.x, Size.y) * 0.5f));
            Gizmos.DrawLine(center, center + normal * normalLength);

            var rangeColor = UnityEngine.Color.Lerp(Color, UnityEngine.Color.white, 0.6f);
            rangeColor.a = 1.0f;
            Gizmos.color = rangeColor;
            Gizmos.DrawWireSphere(center, Range);
        }

        private void UpdateMaterialProperties()
        {
            if (_volumeRenderer == null) return;

            if (LutMat == null)
            {
                _volumeRenderer.enabled = false;
                return;
            }

            if (!_volumeRenderer.enabled) _volumeRenderer.enabled = true;

            GetLightGeometry(out _, out _, out _, out _, out var v0, out var v1, out var v2, out var v3);

            _mpb.Clear();
            _mpb.SetVector(PropV0, new Vector4(v0.x, v0.y, v0.z, 1.0f));
            _mpb.SetVector(PropV1, new Vector4(v1.x, v1.y, v1.z, 1.0f));
            _mpb.SetVector(PropV2, new Vector4(v2.x, v2.y, v2.z, 1.0f));
            _mpb.SetVector(PropV3, new Vector4(v3.x, v3.y, v3.z, 1.0f));
            _mpb.SetVector(PropLightColorIntensity, new Vector4(Color.r, Color.g, Color.b, Intensity));
            _mpb.SetVector(PropParams, new Vector4(Range, DoubleSided ? 1.0f : 0.0f, Diffuse ? 1.0f : 0.0f, Specular ? 1.0f : 0.0f));
            _mpb.SetTexture(PropLut1, LutMat);
            _mpb.SetTexture(PropLut2, LutMag != null ? LutMag : Texture2D.whiteTexture);

            var useEmissionTexture = UseEmissionTexture && EmissionTexture != null;
            _mpb.SetVector(PropEmissionTexST, new Vector4(TextureScale.x, TextureScale.y, TextureOffset.x, TextureOffset.y));
            _mpb.SetVector(PropTextureParams, new Vector4(useEmissionTexture ? 1.0f : 0.0f, SampleCountX, SampleCountY, 0.0f));
            if (useEmissionTexture)
            {
                _mpb.SetTexture(PropEmissionTex, EmissionTexture);
            }

            _volumeRenderer.SetPropertyBlock(_mpb);
        }
    }
}
