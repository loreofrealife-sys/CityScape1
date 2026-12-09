// Distance blur for the built-in render pipeline. Pixels farther than the focus distance
// are softened, like a distant-horizon haze. Used by DistanceBlur.cs.
Shader "Hidden/Cityscape/DistanceBlur"
{
    Properties { _MainTex ("Texture", 2D) = "white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            sampler2D_float _CameraDepthTexture;
            float4 _BlurParams; // x focus, y range, z max radius (pixels), w base softness 0..1

            float4 frag (v2f_img i) : SV_Target
            {
                float depth = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.uv));
                float t = saturate((depth - _BlurParams.x) / max(_BlurParams.y, 1.0));
                t = t * t * (3.0 - 2.0 * t);
                float amount = saturate(t + _BlurParams.w) * _BlurParams.z;

                float4 sum = tex2D(_MainTex, i.uv);
                if (amount < 0.05)
                    return sum;

                float2 px = _MainTex_TexelSize.xy * amount;
                float w = 1.0;
                [unroll]
                for (int k = 1; k <= 12; k++)
                {
                    float r = sqrt(k / 12.0);
                    float a = k * 2.39996;
                    float2 o = float2(cos(a), sin(a)) * r * px;
                    sum += tex2D(_MainTex, i.uv + o);
                    w += 1.0;
                }
                return sum / w;
            }
            ENDCG
        }
    }
    Fallback Off
}
