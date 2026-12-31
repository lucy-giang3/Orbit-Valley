Shader "Snow/LodgeGlass" {
SubShader {
 Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
 Pass {
 Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 struct Data {float4 pos:SV_POSITION; float3 world:TEXCOORD0;};
 Data vert(float3 p:POSITION){
    Data o; o.world=TransformObjectToWorld(p); o.pos=TransformWorldToHClip(o.world); return o;
 }
 half4 frag(Data i):SV_Target {
    float3 v=normalize(GetCameraPositionWS()-i.world);
    float edge=pow(1-abs(v.z),3);
    return half4(.49,.71,.88,.085+.32*edge);
 }
 ENDHLSL
 }
}
}
