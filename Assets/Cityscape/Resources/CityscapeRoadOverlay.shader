// Unlit, vertex-coloured shader for lane markings, medians, node markers, the grid patch and
// the road preview (built-in render pipeline). "Offset -2,-2" pulls it slightly towards the
// camera in the depth buffer, so it does not flicker against the road or terrain when zoomed out.
// Used by RoadSystem. If this file is missing, RoadSystem falls back to Sprites/Default.
Shader "Cityscape/RoadOverlay"
{
    Properties { _Color ("Tint", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off
            ZWrite Off
            Offset -2, -2
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;

            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color * _Color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target { return i.color; }
            ENDCG
        }
    }
    Fallback "Sprites/Default"
}
