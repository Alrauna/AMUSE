// Editor-only BC decode evidence. Integer fetch avoids derivative, filter and wrap state.
Shader "Hidden/Alrauna/Amuse/NativeDecode"
{
    Properties { _MainTex ("Texture", 2D) = "white" {} }
    SubShader
    {
        Pass
        {
            ZTest Always Cull Off ZWrite Off
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            Texture2D<float4> _MainTex;
            int _Mip;
            float4 frag(v2f_img input) : SV_Target
            {
                return _MainTex.Load(int3(input.pos.xy, _Mip));
            }
            ENDCG
        }
    }
    Fallback Off
}
