// Una placa de vidrio: dobla en sus bordes el fondo ya difuminado y le pone un filo de luz.
// Se compila con: fxc /T ps_2_0 /E main /Fo ../Recursos/vidrio.ps vidrio.hlsl
sampler2D forma : register(s0);
sampler2D fondo : register(s1);
float4 lugar : register(c0);    // esquina y tamaño de la placa, como parte del fondo
float4 medidas : register(c1);  // ancho, alto, radio, brillo
float4 luces : register(c2);    // velo, 1/ancho y 1/alto del fondo

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float2 h = (uv - 0.5) * medidas.xy;
    float2 g = abs(h) - medidas.xy * 0.5 + medidas.z;
    float2 lado = h < 0 ? -1 : 1;
    float d = min(max(g.x, g.y), 0) + length(max(g, 0)) - medidas.z;
    float2 b = max(g + 30 - medidas.z, 0) + 0.001;
    float2 n = lado * normalize(b * b);
    float t = saturate(1 + d / 30);
    float lente = t * t * t;
    float3 c = tex2D(fondo, lugar.xy + uv * lugar.zw - n * lente * 9 * luces.yz).rgb * medidas.w;
    c += luces.x * float3(0.92, 1, 0.96) * (1 - 0.45 * uv.y);
    float luz = dot(n, float2(-0.45, -0.893));
    float filo = saturate((d + 1.5) * 0.83);
    c += filo * (0.09 + (luz > 0 ? 0.34 : -0.13) * luz) + lente * 0.07 * abs(luz);
    float a = tex2D(forma, uv).a;
    return float4(saturate(c) * a, a);
}
