// Quita el fondo negro de la animación de entrada: lo que no es luz queda transparente. También pasa su verde al nuevo.
// Se compila con: fxc /T ps_2_0 /E main /Fo ../Recursos/sinnegro.ps sinnegro.hlsl
sampler2D cuadro : register(s0);

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float3 c = tex2D(cuadro, uv).rgb;
    c = saturate(float3(dot(c, float3(0.64, 0.36, 0)), dot(c, float3(0.08, 0.92, 0)), dot(c, float3(-0.2, 0.2, 1))));
    return float4(c, max(c.r, max(c.g, c.b)));
}
