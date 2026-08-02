using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace LTCLight
{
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
        public bool UseContainerSdf;
        [HideInInspector]
        public Bounds SdfBounds = new Bounds(Vector3.zero, new Vector3(2.0f, 1.5f, 2.0f));
        public Texture3D ContainerSdf;
        public MeshFilter InteriorMesh;
        public Vector3Int SdfResolution = new Vector3Int(32, 32, 32);
        [Range(0, 8)]
        public int SdfGridPadding = 2;
        [Range(-0.05f, 0.2f)]
        public float SdfBoundaryOffset = 0.02f;
        [Range(0.0f, 0.2f)]
        public float SdfSoftEdge = 0.03f;

        public GameObject _volumeObject;
        public MeshRenderer _volumeRenderer;
        public MaterialPropertyBlock _mpb;
        public Material _materialInstance;
        private bool _volumeIsCube;

        private static readonly int PropV0 = Shader.PropertyToID("_LTC_V0");
        private static readonly int PropV1 = Shader.PropertyToID("_LTC_V1");
        private static readonly int PropV2 = Shader.PropertyToID("_LTC_V2");
        private static readonly int PropV3 = Shader.PropertyToID("_LTC_V3");
        private static readonly int PropLightColorIntensity = Shader.PropertyToID("_LTC_LightColorIntensity");
        private static readonly int PropParams = Shader.PropertyToID("_LTC_Params");
        private static readonly int PropLut1 = Shader.PropertyToID("_Udon_LTCGI_lut1");
        private static readonly int PropLut2 = Shader.PropertyToID("_Udon_LTCGI_lut2");
        private static readonly int PropSdfTex = Shader.PropertyToID("_LTC_SdfTex");
        private static readonly int PropSdfMin = Shader.PropertyToID("_LTC_SdfMin");
        private static readonly int PropSdfInvSize = Shader.PropertyToID("_LTC_SdfInvSize");
        private static readonly int PropSdfParams = Shader.PropertyToID("_LTC_SdfParams");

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

            var needCube = UseContainerSdf && ContainerSdf != null;
            if (_volumeObject != null && _volumeIsCube != needCube)
            {
                DestroyImmediate(_volumeObject);
                _volumeObject = null;
                _volumeRenderer = null;
            }

            if (_volumeObject == null)
            {
                _volumeObject = GameObject.CreatePrimitive(needCube ? PrimitiveType.Cube : PrimitiveType.Sphere);
                _volumeObject.name = "LTCAreaLightVolume";
                _volumeIsCube = needCube;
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

            if (UseContainerSdf && ContainerSdf != null)
            {
                _volumeObject.transform.SetParent(null, false);
                _volumeObject.transform.position = SdfBounds.center;
                _volumeObject.transform.rotation = Quaternion.identity;
                _volumeObject.transform.localScale = Vector3.Max(SdfBounds.size, Vector3.one * 0.001f);
            }
            else
            {
                _volumeObject.transform.SetParent(transform, false);
                _volumeObject.transform.localPosition = Vector3.zero;
                _volumeObject.transform.localRotation = Quaternion.identity;
                var diameter = Range * 2.0f;
                _volumeObject.transform.localScale = new Vector3(diameter, diameter, diameter);
            }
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

            if (UseContainerSdf)
            {
                Gizmos.color = new Color(1.0f, 0.6f, 0.0f, 0.9f);
                Gizmos.DrawWireCube(SdfBounds.center, SdfBounds.size);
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

            var sdfEnabled = UseContainerSdf && ContainerSdf != null;
            if (sdfEnabled)
            {
                var b = SdfBounds;
                var size = Vector3.Max(b.size, Vector3.one * 0.001f);
                _mpb.SetVector(PropSdfMin, new Vector4(b.min.x, b.min.y, b.min.z, 0.0f));
                _mpb.SetVector(PropSdfInvSize, new Vector4(1.0f / size.x, 1.0f / size.y, 1.0f / size.z, 0.0f));
                _mpb.SetVector(PropSdfParams, new Vector4(1.0f, SdfBoundaryOffset, SdfSoftEdge, 0.0f));
                _mpb.SetTexture(PropSdfTex, ContainerSdf);
            }
            else
            {
                _mpb.SetVector(PropSdfMin, Vector4.zero);
                _mpb.SetVector(PropSdfInvSize, Vector4.zero);
                _mpb.SetVector(PropSdfParams, Vector4.zero);
            }

            _volumeRenderer.SetPropertyBlock(_mpb);
        }
    }
}
