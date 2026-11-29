using GrimPlanner.App.Builder;
using GrimPlanner.Core.Painting;
using Godot;
using Decal = GrimPlanner.Core.Painting.Decal;

namespace GrimPlanner.App.Painting;

/// <summary>
/// The material of a painted part: vertex colours (linear), metal flag in UV2.x, and up to four
/// decals projected along their normal. Written for the Compatibility renderer: no decal nodes,
/// plain uniforms only.
/// </summary>
public static class PaintShader
{
    private const string Code = """
        shader_type spatial;
        render_mode cull_back;

        uniform sampler2D decal0 : source_color, filter_linear_mipmap, repeat_disable;
        uniform sampler2D decal1 : source_color, filter_linear_mipmap, repeat_disable;
        uniform sampler2D decal2 : source_color, filter_linear_mipmap, repeat_disable;
        uniform sampler2D decal3 : source_color, filter_linear_mipmap, repeat_disable;
        uniform int decal_count = 0;
        // per decal: u, v and depth as dot(position, xyz) + w, in the part's own space
        uniform vec4 decal_u[4];
        uniform vec4 decal_v[4];
        uniform vec4 decal_w[4];
        uniform vec3 highlight = vec3(0.0);

        varying vec3 model_pos;
        varying vec3 model_normal;

        // vertex colours arrive as sRGB, 8 bits per channel; light is computed in linear space
        vec3 srgb_to_linear(vec3 c) {
            return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
        }

        void vertex() {
            model_pos = VERTEX;
            model_normal = NORMAL;
        }

        vec4 decal_at(int i, vec2 uv) {
            if (i == 0) { return texture(decal0, uv); }
            if (i == 1) { return texture(decal1, uv); }
            if (i == 2) { return texture(decal2, uv); }
            return texture(decal3, uv);
        }

        void fragment() {
            vec3 albedo = srgb_to_linear(COLOR.rgb);
            float metal = UV2.x;
            vec3 n = normalize(model_normal);
            for (int i = 0; i < 4; i++) {
                if (i >= decal_count) { break; }
                vec2 uv = vec2(dot(decal_u[i].xyz, model_pos) + decal_u[i].w, dot(decal_v[i].xyz, model_pos) + decal_v[i].w);
                float depth = dot(decal_w[i].xyz, model_pos) + decal_w[i].w;
                float facing = dot(n, normalize(decal_w[i].xyz));
                // sampled outside the test so mipmaps see smooth derivatives (no seams at the edge)
                vec4 c = decal_at(i, clamp(uv, 0.0, 1.0));
                float inside = step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0)
                    * step(abs(depth), 1.0) * step(0.25, facing);
                albedo = mix(albedo, c.rgb, c.a * inside);
                metal = mix(metal, 0.0, c.a * inside);
            }
            ALBEDO = albedo + highlight * COLOR.a;
            METALLIC = metal * 0.85;
            ROUGHNESS = mix(0.6, 0.3, metal);
        }
        """;

    private static Shader? _shader;

    public static ShaderMaterial Material()
    {
        _shader ??= new Shader { Code = Code };
        return new ShaderMaterial { Shader = _shader };
    }

    /// <summary>Sets the decal uniforms; images are already-loaded textures in the same order.</summary>
    public static void SetDecals(ShaderMaterial material, IReadOnlyList<(Decal Decal, Texture2D Image)> decals)
    {
        var count = Math.Min(decals.Count, NodePaint.MaxDecals);
        var u = new Vector4[4];
        var v = new Vector4[4];
        var w = new Vector4[4];
        for (var i = 0; i < count; i++)
        {
            var (decal, image) = decals[i];
            // file space → the Y-up space the part's mesh is drawn in
            var position = SpaceGodot.ToGodot(decal.Position);
            var normal = SpaceGodot.ToGodot(decal.Normal).Normalized();
            var up = SpaceGodot.ToGodot(decal.Up);
            up = (up - normal * up.Dot(normal)).Normalized();
            if (!up.IsFinite() || up.LengthSquared() < 1e-6f)
            {
                up = Mathf.Abs(normal.Y) > 0.9f ? Vector3.Forward : Vector3.Up;
                up = (up - normal * up.Dot(normal)).Normalized();
            }
            var right = up.Cross(normal);
            // the size is the longer side of the image; the other side keeps its proportions
            var aspect = image.GetHeight() > 0 ? image.GetWidth() / (float)image.GetHeight() : 1f;
            var width = aspect >= 1f ? decal.Size : decal.Size * aspect;
            var height = aspect >= 1f ? decal.Size / aspect : decal.Size;
            // u grows to the right, v grows downwards (image rows), depth band is ±half the size
            u[i] = new Vector4(right.X / width, right.Y / width, right.Z / width, 0.5f - right.Dot(position) / width);
            v[i] = new Vector4(-up.X / height, -up.Y / height, -up.Z / height, 0.5f + up.Dot(position) / height);
            var band = decal.Size * 0.5f;
            w[i] = new Vector4(normal.X / band, normal.Y / band, normal.Z / band, -normal.Dot(position) / band);
            material.SetShaderParameter($"decal{i}", image);
        }
        material.SetShaderParameter("decal_count", count);
        material.SetShaderParameter("decal_u", u);
        material.SetShaderParameter("decal_v", v);
        material.SetShaderParameter("decal_w", w);
    }

    public static void SetHighlight(ShaderMaterial material, bool on) =>
        material.SetShaderParameter("highlight", on ? new Vector3(0.18f, 0.16f, 0.08f) : Vector3.Zero);
}
