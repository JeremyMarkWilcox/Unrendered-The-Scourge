// The Dream's look pass: greyscale, posterised, with an ordered dither.
//
// Runs on the SubViewportContainer, so it sees the finished 480x270 image and nothing in the 3D scene
// needs to know about it.
//
// Ordinary surfaces are capped at `white_clamp` and can never reach white. Anything with colour in it is
// turned pure white, so tinting a material in the editor marks it as a point of interest. The test is
// colour and not brightness, because a wall close to a light would pass any brightness threshold.
shader_type canvas_item;
render_mode unshaded;

// How many greys the world gets.
uniform int levels : hint_range(2, 16) = 6;

// The brightest an ordinary surface can be.
uniform float white_clamp : hint_range(0.4, 1.0) = 0.82;

// How much colour a pixel needs to count as notable. The world is authored in greyscale, so this is only
// a noise floor.
uniform float signal_chroma : hint_range(0.0, 0.5) = 0.04;

// Strength of the ordered dither. Tune it together with `levels`.
uniform float dither_strength : hint_range(0.0, 1.0) = 0.7;

// 8x8 Bayer matrix, not normalised.
const float BAYER[64] = {
	0.0,  32.0,  8.0, 40.0,  2.0, 34.0, 10.0, 42.0,
	48.0, 16.0, 56.0, 24.0, 50.0, 18.0, 58.0, 26.0,
	12.0, 44.0,  4.0, 36.0, 14.0, 46.0,  6.0, 38.0,
	60.0, 28.0, 52.0, 20.0, 62.0, 30.0, 54.0, 22.0,
	3.0,  35.0, 11.0, 43.0,  1.0, 33.0,  9.0, 41.0,
	51.0, 19.0, 59.0, 27.0, 49.0, 17.0, 57.0, 25.0,
	15.0, 47.0,  7.0, 39.0, 13.0, 45.0,  5.0, 37.0,
	63.0, 31.0, 55.0, 23.0, 61.0, 29.0, 53.0, 21.0
};

void fragment() {
	// COLOR already includes the texture and the modulate, so a fade on the container still works.
	vec4 src = COLOR;
	float chroma = max(max(src.r, src.g), src.b) - min(min(src.r, src.g), src.b);

	if (chroma >= signal_chroma) {
		// Notable: pure white and never dithered, so that it stays readable when it is only a few pixels wide.
		COLOR = vec4(vec3(1.0), src.a);
	} else {
		float lum = dot(src.rgb, vec3(0.2126, 0.7152, 0.0722));

		// The dither has to sit on the 480x270 grid. FRAGCOORD is in screen pixels here, so use UV.
		vec2 px = floor(UV * vec2(textureSize(TEXTURE, 0)));
		ivec2 cell = ivec2(int(mod(px.x, 8.0)), int(mod(px.y, 8.0)));
		float d = (BAYER[cell.y * 8 + cell.x] / 64.0) - 0.5;

		float steps = float(levels - 1);
		float v = clamp(lum, 0.0, 1.0);
		float q = clamp(floor(v * steps + d * dither_strength + 0.5) / steps, 0.0, 1.0);

		COLOR = vec4(vec3(q * white_clamp), src.a);
	}
}
