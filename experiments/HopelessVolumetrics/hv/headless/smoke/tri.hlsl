cbuffer Tint : register(b1) { float4 Color; };
void __vertex_shader(float4 p : POSITION, out float4 sv : SV_Position)
{ sv = p; }
void __pixel_shader(float4 sv : SV_Position, out float4 o : SV_Target0)
{ o = Color; }
