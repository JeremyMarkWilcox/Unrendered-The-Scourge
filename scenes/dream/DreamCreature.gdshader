// Dream creatures, drawn as moving line noise.
//
// The world only has two greys (see DreamLook.gdshader), so a creature cannot stand out by brightness.
// It stands out by pattern instead: the world is an ordered dither, and a creature is random lines.
// Unshaded, so that a creature looks the same in the light and in the dark.
//
// DreamLook turns any tinted pixel white. Items are solid white and creatures are lined, which is how
// the player tells them apart.
shader_type spatial;
render_mode unshaded;

// Tint of a lit line. The look pass replaces it with white, so any colour works.
uniform vec3 signal_tint : source_color = vec3(1.0, 0.15, 0.15);

// Off: lines are fixed to the body and move with it. On: lines are fixed to the screen, for bosses.
uniform bool screen_space_lines = false;

// Larger is chunkier, in both modes.
uniform float line_thickness : hint_range(1.0, 16.0) = 3.0;

// Fraction of lines that are lit.
uniform float line_density : hint_range(0.0, 1.0) = 0.5;

// How much the lines break up. At 0 a line is lit along its whole width; higher values tear it into cells.
uniform float line_break : hint_range(0.0, 1.0) = 0.0;
uniform float break_size : hint_range(1.0, 64.0) = 10.0;

// Pattern changes per second. 0 is static.
uniform float crawl_hz : hint_range(0.0, 30.0) = 7.0;

// When off, lit lines stay grey at `capped_value` instead of turning white.
uniform bool reach_white = true;
uniform float capped_value : hint_range(0.0, 1.0) = 0.4;

// Body mode only. 0 keeps lines fixed on the model. 1 keeps their size in pixels constant, so more of
// them appear as the player gets closer.
uniform float distance_compensation : hint_range(0.0, 1.0) = 0.0;
uniform float reference_distance : hint_range(0.5, 20.0) = 3.0;

// Draw a quad that always faces the camera instead of the model.
uniform bool billboard = false;

// Cut the billboard to a capsule shape, as a stand-in until there is real art.
uniform bool silhouette_from_uv = false;

varying vec3 body_position;

// Derived from position, so that two creatures sharing a material do not show the same pattern.
varying float instance_seed;

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

void vertex() {
	body_position = VERTEX;
	instance_seed = fract(dot(MODEL_MATRIX[3].xyz, vec3(0.7311, 0.4523, 0.9137)) * 13.71) * 97.0;

	if (billboard) {
		// Face the camera, keeping only the model's translation.
		MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
			INV_VIEW_MATRIX[0],
			INV_VIEW_MATRIX[1],
			INV_VIEW_MATRIX[2],
			MODEL_MATRIX[3]);
	}
}

void fragment() {
	if (silhouette_from_uv) {
		// A vertical capsule in UV space.
		vec2 p = (UV - 0.5) * 2.0;
		if (length(vec2(p.x, max(abs(p.y) - 0.45, 0.0))) > 0.55) {
			discard;
		}
	}

	float line;
	float across;
	if (screen_space_lines) {
		// FRAGCOORD is in the SubViewport's own 480x270 pixels here.
		line = floor(FRAGCOORD.y / line_thickness);
		across = FRAGCOORD.x;
	} else {
		// VERTEX is in view space here, so its length is the distance to the camera.
		float lines_per_metre = 30.0 / line_thickness;
		lines_per_metre *= mix(
			1.0,
			reference_distance / max(length(VERTEX), 0.5),
			distance_compensation);
		line = floor(body_position.y * lines_per_metre);
		across = body_position.x * lines_per_metre;
	}

	float step_index = floor(TIME * crawl_hz);
	float cell = floor(across / break_size);

	// One roll for the whole line and one for this cell. `line_break` decides which one the cell uses.
	float shared = hash(vec2(line + instance_seed, step_index));
	float own = hash(vec2((line * 131.0) + cell + instance_seed, step_index + 3.7));
	float torn = hash(vec2((line * 17.0) + cell, instance_seed + 5.3));

	float roll = torn < line_break ? own : shared;
	float lit = roll < line_density ? 1.0 : 0.0;

	ALBEDO = mix(vec3(0.0), reach_white ? signal_tint : vec3(capped_value), lit);
}
