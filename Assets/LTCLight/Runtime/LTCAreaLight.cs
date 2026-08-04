using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace LTCLight
{
    public enum SdfShadowCornerMode
    {
        Center = 0,
        TwoCorners = 1,
        FourCorners = 2,
    }

    [ExecuteInEditMode]
    public sealed class LTCAreaLight : MonoBehaviour
    {
        private const float MinRange = 0.01f;
        private const string DefaultVolumeMaterialPath = "Assets/LTCLight/Shaders/LTCLight_AreaLightVolume.mat";

        public Vector2 Size = new Vector2(1.0f, 1.0f);
        public float Range = 5.0f;
        public Color Color = Color.white;
        public float Intensity = 1.0f;
        public bool DoubleSided;
        public bool Diffuse = true;
        public bool Specular = true;
        public Texture2D LutMat;
        public Texture2D LutMag;

        // SDF shadow.
        [Tooltip("用烘焙好的遮挡物距离场做实时软阴影（均匀固定步长采样）。")]
        public bool UseSdfShadow;
        [HideInInspector]
        public Bounds ShadowSdfBounds = new Bounds(Vector3.zero, new Vector3(2.0f, 1.5f, 2.0f));
        public Texture3D ShadowSdf;
        [Range(4, 64)]
        [Tooltip("每条阴影射线均匀采样的次数。越高阴影越完整、越不容易漏掉薄面，开销越大。")]
        public int SdfShadowSteps = 32;
        [Range(0.5f, 32.0f)]
        [Tooltip("软阴影系数 k（越大阴影越硬、半影越窄）。")]
        public float SdfShadowSoftness = 8.0f;
        [Range(0.0f, 0.2f)]
        [Tooltip("射线起点沿法线偏移量，用于避免自阴影。")]
        public float SdfShadowBias = 0.02f;
        [Tooltip("阴影射线角采样模式：Center = 只向面光中心采样（最快）；TwoCorners = 向两个对角采样并平均（折中）；FourCorners = 向四个角采样并平均（最柔和、最贵）。")]
        public SdfShadowCornerMode SdfShadowCornerMode = SdfShadowCornerMode.FourCorners;
        [Tooltip("自适应步数：空旷区域（SDF 净空大）自动加大步长跳过，接近遮挡物表面时自动加密采样，可在同一步数预算下改善边缘锯齿并降低空旷区域开销。")]
        public bool SdfShadowAdaptive = true;
        [Range(0.1f, 1.0f)]
        [Tooltip("自适应步长安全系数：每步最多走当前 SDF 距离的该倍数，越小越保守、越不容易跳过薄遮挡物。")]
        public float SdfAdaptiveStepScale = 0.5f;
        [Range(0.25f, 1.0f)]
        [Tooltip("近表面最小步长 = 均匀步长 × 该系数；越小近表面采样越密，最坏步数 = Steps / 该系数。")]
        public float SdfAdaptiveStepMinFactor = 0.5f;
        [Range(2.0f, 16.0f)]
        [Tooltip("空旷区域最大步长 = 均匀步长 × 该系数；越大空旷区跳得越快、平均步数越少。")]
        public float SdfAdaptiveStepMaxFactor = 8.0f;

        // SDF bake box.
        [Tooltip("框选烘焙的世界空间范围，可在 Scene 视图中直接拖拽调整。")]
        public Bounds SdfBakeBox = new Bounds(Vector3.zero, new Vector3(4.0f, 3.0f, 4.0f));
        [Tooltip("收集规则：true = Renderer 包围盒与烘焙框相交即纳入；false = 必须完全位于烘焙框内。")]
        public bool SdfBakeIncludeIntersecting = true;
        [Tooltip("仅烘焙当前在 Hierarchy / 场景中选中的物体（及其子物体）。可避免把探针、地面等辅助物烘焙进距离场。")]
        public bool SdfBakeSelectedOnly;
        [Tooltip("把封闭（watertight）网格烘焙为实心：内部体素标记为遮挡。仅适用于封闭网格，开放网格请勿开启。")]
        public bool SdfBakeSolid;
        [Tooltip("烘焙时明确排除的物体。烘焙前可在 Scene 视图绿色线框预览中确认哪些 Renderer 会被纳入。")]
        public List<GameObject> SdfBakeExcluded = new List<GameObject>();
        [Tooltip("烘焙网格分辨率。阴影建议 96–128。")]
        public Vector3Int SdfResolution = new Vector3Int(64, 64, 64);
        [Range(0, 8)]
        [Tooltip("烘焙网格在框基础上向外扩展的体素数，避免轴对齐表面恰好落在网格面上。")]
        public int SdfGridPadding = 2;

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
        private static readonly int PropLut1 = Shader.PropertyToID("_Udon_LTCGI_lut1");
        private static readonly int PropLut2 = Shader.PropertyToID("_Udon_LTCGI_lut2");
        private static readonly int PropShadowSdfTex = Shader.PropertyToID("_LTC_ShadowSdfTex");
        private static readonly int PropShadowSdfMin = Shader.PropertyToID("_LTC_ShadowSdfMin");
        private static readonly int PropShadowSdfInvSize = Shader.PropertyToID("_LTC_ShadowSdfInvSize");
        private static readonly int PropShadowParams = Shader.PropertyToID("_LTC_ShadowParams");
        private static readonly int PropShadowCorners = Shader.PropertyToID("_LTC_ShadowCorners");
        private static readonly int PropShadowAdaptive = Shader.PropertyToID("_LTC_ShadowAdaptive");

        #if UNITY_EDITOR
        private static Texture2D _cachedLutMat;
        private static Texture2D _cachedLutMag;
        #endif

        private void Reset()
        {
            TryAutoAssignVolumeMaterial();
            TryAutoAssignLuts();
            EnsureMaterialLuts();
        }

        private void OnEnable()
        {
            TryAutoAssignVolumeMaterial();
            TryAutoAssignLuts();
            EnsureVolume();
            EnsureMaterialLuts();
            UpdateVolumeTransform();
            UpdateMaterialProperties();
        }

        private void OnDisable()
        {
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
            EnsureMaterialLuts();
            UpdateVolumeTransform();
            UpdateMaterialProperties();
        }

        private void OnValidate()
        {
            if (Range < MinRange) Range = MinRange;
            if (Size.x < 0.0f) Size.x = 0.0f;
            if (Size.y < 0.0f) Size.y = 0.0f;
            var bakeBoxSize = SdfBakeBox.size;
            if (bakeBoxSize.x <= 0.0f || bakeBoxSize.y <= 0.0f || bakeBoxSize.z <= 0.0f)
            {
                SdfBakeBox = new Bounds(SdfBakeBox.center, Vector3.Max(bakeBoxSize, Vector3.one * 0.01f));
            }
            TryAutoAssignVolumeMaterial();
            TryAutoAssignLuts();
            EnsureMaterialLuts();
        }

        private void EnsureMaterialLuts()
        {
            if (LutMat == null) return;

            var mat = _materialInstance;
            if (mat == null && _volumeRenderer != null) mat = _volumeRenderer.sharedMaterial;
            if (mat == null) return;

            var changed = false;
            if (mat.GetTexture(PropLut1) != LutMat)
            {
                mat.SetTexture(PropLut1, LutMat);
                changed = true;
            }

            var lutMag = LutMag != null ? LutMag : Texture2D.whiteTexture;
            if (mat.GetTexture(PropLut2) != lutMag)
            {
                mat.SetTexture(PropLut2, lutMag);
                changed = true;
            }

            #if UNITY_EDITOR
            if (changed) EditorUtility.SetDirty(mat);
            #endif
        }

        private void TryAutoAssignVolumeMaterial()
        {
            #if UNITY_EDITOR
            if (_materialInstance != null) return;

            _materialInstance = AssetDatabase.LoadAssetAtPath<Material>(DefaultVolumeMaterialPath);
            if (_materialInstance != null && !_materialInstance.enableInstancing)
            {
                _materialInstance.enableInstancing = true;
                EditorUtility.SetDirty(_materialInstance);
            }
            #endif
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

            if (_volumeRenderer != null)
            {
                if (_materialInstance != null)
                {
                    if (!_materialInstance.enableInstancing)
                    {
                        _materialInstance.enableInstancing = true;
                        #if UNITY_EDITOR
                        EditorUtility.SetDirty(_materialInstance);
                        #endif
                    }
                    _volumeRenderer.sharedMaterial = _materialInstance;
                }
                else
                {
                    _volumeRenderer.enabled = false;
                }
            }
        }

        private void UpdateVolumeTransform()
        {
            if (_volumeObject == null) return;

            _volumeObject.transform.SetParent(transform, false);
            _volumeObject.transform.localPosition = Vector3.zero;
            _volumeObject.transform.localRotation = Quaternion.identity;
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

            if (UseSdfShadow)
            {
                Gizmos.color = new Color(1.0f, 0.2f, 1.0f, 0.9f);
                Gizmos.DrawWireCube(ShadowSdfBounds.center, ShadowSdfBounds.size);
            }
        }

        private void UpdateMaterialProperties()
        {
            if (_volumeRenderer == null) return;

            if (_materialInstance == null)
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

            var shadowEnabled = UseSdfShadow && ShadowSdf != null;
            if (shadowEnabled)
            {
                var b = ShadowSdfBounds;
                var size = Vector3.Max(b.size, Vector3.one * 0.001f);
                _mpb.SetVector(PropShadowSdfMin, new Vector4(b.min.x, b.min.y, b.min.z, 0.0f));
                _mpb.SetVector(PropShadowSdfInvSize, new Vector4(1.0f / size.x, 1.0f / size.y, 1.0f / size.z, 0.0f));
                _mpb.SetVector(PropShadowParams, new Vector4(1.0f, SdfShadowSoftness, SdfShadowBias, SdfShadowSteps));
                _mpb.SetFloat(PropShadowCorners, (float)SdfShadowCornerMode);
                _mpb.SetVector(PropShadowAdaptive, new Vector4(
                    SdfShadowAdaptive ? 1.0f : 0.0f,
                    Mathf.Clamp(SdfAdaptiveStepScale, 0.1f, 1.0f),
                    Mathf.Clamp(SdfAdaptiveStepMinFactor, 0.25f, 1.0f),
                    Mathf.Clamp(SdfAdaptiveStepMaxFactor, 1.0f, 16.0f)));
                _mpb.SetTexture(PropShadowSdfTex, ShadowSdf);
            }
            else
            {
                _mpb.SetVector(PropShadowParams, Vector4.zero);
                _mpb.SetFloat(PropShadowCorners, 0.0f);
                _mpb.SetVector(PropShadowAdaptive, Vector4.zero);
            }

            _volumeRenderer.SetPropertyBlock(_mpb);
        }
    }
}
