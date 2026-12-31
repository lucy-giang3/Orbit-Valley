Shader "Snow/Beacon" {
Properties { _Color ("Light",Color)=(1,1,1,1) }
SubShader { Tags { "RenderType"="Opaque" }
Pass {
HLSLPROGRAM
#pragma vertex vert
#pragma fragment frag
#pragma multi_compile_fog
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
float4 _Color;
struct Output { float4 pos:SV_POSITION; float fog:TEXCOORD0; };
Output vert(float4 v:POSITION){Output o; o.pos=TransformObjectToHClip(v.xyz);o.fog=ComputeFogFactor(o.pos.z);return o;}
half4 frag(Output i):SV_Target{return half4(MixFog(_Color.rgb,i.fog),1);}
ENDHLSL
}
}
}
