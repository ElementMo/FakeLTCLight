using UnityEngine;

namespace LTCLightMinimal
{
    public sealed class LTCLightGlobals : MonoBehaviour
    {
        public Texture2D Lut1;
        public Texture2D Lut2;

        private static readonly int PropLut1 = Shader.PropertyToID("_Udon_LTCGI_lut1");
        private static readonly int PropLut2 = Shader.PropertyToID("_Udon_LTCGI_lut2");

        private void OnEnable()
        {
            Apply();
        }

        private void OnValidate()
        {
            Apply();
        }

        private void Apply()
        {
            if (Lut1 != null) Shader.SetGlobalTexture(PropLut1, Lut1);
            if (Lut2 != null) Shader.SetGlobalTexture(PropLut2, Lut2);
        }
    }
}

