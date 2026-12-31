Shader "Snow/Finish" {
SubShader {
 Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
 Pass {
 Cull Off ZWrite Off Blend SrcAlpha One
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 struct Data {float4 pos:SV_POSITION; float2 uv:TEXCOORD0;};
 Data vert(float4 p:POSITION,float2 uv:TEXCOORD0){
    Data o; o.pos=TransformObjectToHClip(p.xyz); o.uv=uv; return o;
 }
 half4 frag(Data i):SV_Target {
    float h=i.uv.y;
    float pulse=.86+.14*sin(_Time.y*3);
    float glow=exp(-abs(h-.18)*12);
    float checks=fmod(floor(i.uv.x*3)+floor(h*7),2);
    float band=step(.2858,h)*step(h,.5714)*checks;
    return half4(1,.55,.095,(.12+glow+.33*band)*pulse*(1-smoothstep(.55,1,h)));
 }
 ENDHLSL
 }
}
}
