// CALIBRATION: how does a matrix uploaded as 16 consecutive floats appear to
// the shader? FXC packs cbuffer matrices column-major by default; glslang
// decorates them RowMajor. If those disagree, every matrix in the harness is
// silently transposed against the game. Measured, not assumed.
cbuffer M : register(b1) { matrix Mat; };
void __vertex_shader(float4 p : POSITION, out float4 sv : SV_Position) { sv = p; }
void __pixel_shader(float4 sv : SV_Position, out float4 o : SV_Target0)
{
	// _41 is 3 under column-major packing, 12 under row-major.
	o = float4(Mat._41, Mat._11, Mat._13, Mat._22);
}
