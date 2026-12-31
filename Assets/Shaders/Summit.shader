Shader "Snow/Summit" {
SubShader {
 Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
 Cull Off ZWrite Off
 Pass {
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 struct Sky { float4 pos:SV_POSITION; float3 dir:TEXCOORD0; };
 Sky vert(float4 vertex:POSITION){
    Sky o; o.pos=TransformObjectToHClip(vertex.xyz); o.dir=vertex.xyz; return o;
 }
 float hash(float2 p){return frac(sin(dot(p,float2(31.17,73.51)))*4123.83);}
 float ridge(float a){return .081+.049*sin(a*9)+.021*sin(a*24)+.009*sin(a*69)+.003*cos(a*164);}
 half4 frag(Sky i):SV_Target {
    float3 d=normalize(i.dir);
    float a=atan2(d.x,d.z);
    float3 sky=lerp(float3(.052,.102,.209),float3(.002,.006,.038),smoothstep(-.025,.51,d.y));
    float2 p=float2(a,asin(d.y))*187;
    float star=hash(floor(p));
    sky+=smoothstep(.962,1,star)*(1-smoothstep(.025,.18,length(frac(p)-.5)))*smoothstep(.07,.42,d.y);
    float r=length(d-normalize(float3(-.34,.31,1)));
    sky+=float3(.6,.81,1)*(.16*exp(-r*12)+1-smoothstep(.035,.036,r));
    float peak=ridge(a);
    if(d.y<peak) sky=lerp(float3(.037,.066,.135),float3(.16,.24,.37),smoothstep(peak-.017-.013*sin(51*a),peak,d.y));
    if(d.y<ridge(a+1.7)*.6) sky=float3(.028,.052,.104);
    return half4(sky,1);
 }
 ENDHLSL
 }
}
}
