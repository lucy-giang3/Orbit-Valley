Shader "Snow/Village" {
Properties { _Lodge ("Timber lodge", Float) = 0
 _SurfaceKind ("Surface", Float) = 0 }
SubShader {
 Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
 Pass {
 Cull Off
 HLSLPROGRAM
 #pragma target 3.5
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile_fog
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 float _Lodge, _SurfaceKind;
 struct Data {float4 pos:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; float fog:TEXCOORD2; float4 panel:TEXCOORD3; nointerpolation float2 cell:TEXCOORD4;};
 Data vert(float4 v:POSITION,float3 n:NORMAL,float2 uv:TEXCOORD0,float2 band:TEXCOORD1,float2 cell:TEXCOORD2){
    Data o; o.cell=cell; o.panel=float4(uv,band);
    o.world=TransformObjectToWorld(v.xyz);
    o.normal=TransformObjectToWorldNormal(n);
    o.pos=TransformWorldToHClip(o.world);
    o.fog=ComputeFogFactor(o.pos.z);
    return o;
 }
 float hash(float2 p){
    float3 q=frac(p.xyx*float3(.1031,.103,.0973));
    q+=dot(q,q.yzx+33.33); return frac((q.x+q.y)*q.z);
 }
 float noise(float2 uv){
    float2 p=floor(uv), t=smoothstep(0,1,frac(uv));
    return lerp(lerp(hash(p),hash(p+float2(1,0)),t.x),lerp(hash(p+float2(0,1)),hash(p+1),t.x),t.y);
 }
 // Staggered courses with recessed mortar and a bevel along the top of each block.
 float3 masonry(float2 uv,float3 baseColor,float stagger){
    uv.x+=floor(uv.y)*stagger;
    float2 cell=frac(uv);
    float2 border=min(cell,1-cell)*float2(2,1);
    float edge=min(border.x,border.y);
    float tone=.74+hash(floor(uv))*.45+.20*noise(uv*7);
    float relief=lerp(.32,1,smoothstep(.018,.066,edge))+.33*smoothstep(.9,.97,cell.y);
    return baseColor*lerp(tone*relief,1,saturate(length(fwidth(uv))*.7));
 }
 half4 frag(Data i, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC):SV_Target {
    float3 n=normalize(i.normal);
    float3 p=i.world;
    float2 uv=float2(abs(n.x)>abs(n.z)?p.z:p.x,p.y);
    float3 color;
    float3 glow=0;
    // Metre-scale box projection stays continuous across separately scaled FBX parts.
    if(abs(n.y)>.9) uv=p.xz;
    float3 stone=masonry(uv/float2(1.42,.65),float3(.114,.142,.175),.5);
    float3 trim=_Lodge>.5?float3(.14,.057,.022):float3(.46,.34,.235);
    color=stone*(.79+.36*noise(uv*3.6));
    if(_SurfaceKind<.5){
        if(_Lodge>.5){
            float grain=noise(uv*float2(.42,9))+.27*noise(uv*float2(2,39));
            color=masonry(uv/float2(8,.44),float3(.235,.082,.027),.53)*(.68+.49*grain);
            if(frac(uv.x/5.1)<.049) color=trim*.52;
        }
    } else if(_SurfaceKind<1.5){
        float2 roof=abs(n.y)<.025 ? uv : (abs(n.x)>abs(n.z)?p.zx:p.xz);
        float2 tile=roof/float2(.68,.51);
        color=masonry(tile,float3(.31,.098,.044),.5);
        color*=.78+.29*sin(frac(tile.x)*3.14159)+.19*frac(tile.y);
        if(_Lodge>.5)color*=float3(.44,.44,.55);
        // Some roof sheets have reversed winding. Cover only the exposed top.
        n=IS_FRONT_VFACE(facing,n,-n);
        float drift=noise(p.xz*float2(.22,.38)+p.y*.17);
        // Deep drifts bury the tile seams, with cooler shadows in shallow pockets.
        float depth=smoothstep(.12,.84,drift);
        float cover=smoothstep(.24,.62,n.y)*lerp(.86,.995,depth);
        float3 snow=lerp(float3(.56,.69,.90),float3(.88,.94,1.0),depth);
        color=lerp(color,snow,cover);
    } else if(_SurfaceKind<2.5){
        color=trim*(.76+.24*noise(uv*float2(.51,8)));
        if(n.y>.99)color=float3(.43,.51,.64);
    } else if(_SurfaceKind<3.5){
        color=stone*.68;
    } else if(_SurfaceKind<4.5){
        // Only full quads baked on a vertical facade are eligible for glass.
        float2 local=abs(i.panel.xy-.5)*float2(2.68,3.58);
        float2 frame=local-float2(1.10,1.53);
        color=trim;
        if(max(frame.x,frame.y)<.085)color=float3(.043,.022,.014);
        if(abs(n.y)<.025 && p.y>i.panel.z && p.y<i.panel.w &&
           max(frame.x,frame.y)<0 && local.x>.057 && local.y>.059 && abs(local.y-.78)>.045){
            float cell=hash(round(i.cell));
            color=float3(.022,.042,.08);
            if(cell>.29)glow=float3(1,.51,.165)*(.55+cell*.86)*(1-.22*local.y);
        }
    } else {
        float2 door=i.panel.xy;
        float x=abs(door.x-.5);
        color=trim;
        if(x<.434 && door.y<.936){
            color=float3(.163,.057,.019)*(.48+noise(door*float2(39,3)));
            if(x<.012 || frac(door.x*12)<.045)color*=.37;
            if(door.y>.61 && door.y<.885 && abs(x-.22)<.166)
                color=float3(.072,.125,.18);
            if(length(float2(x-.066,1.41*(door.y-.43)))<.032)
                color=float3(1,.51,.095);
        }
    }
    color*=.39+.36*saturate(dot(n,normalize(float3(-.48,.68,-.77))));
    return half4(MixFog(color+glow,i.fog),1);
 }
 ENDHLSL
 }
}
}
