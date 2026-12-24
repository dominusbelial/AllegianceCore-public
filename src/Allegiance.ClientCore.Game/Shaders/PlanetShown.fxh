// SK3B — shared by Planet.fx and PlanetShatter.fx.

// From light to the screen: the curve and colour handling of the stills.
float3 Shown(float3 light)
{
    float3 x = max(float3(dot(light, float3(0.6042, 0.2940, 0.0942)), dot(light, float3(0.1094, 0.7606, 0.1222)), dot(light, float3(0.0882, 0.1799, 0.7302))), 0.0000001);
    float3 p = pow(x, float3(0.8117, 0.8117, 0.8117));
    float3 d = 1.0947 * pow(p / (p + 0.16955), float3(3.43785, 3.43785, 3.43785));
    float3 o = float3(dot(d, float3(1.6396, -0.5071, -0.1367)), dot(d, float3(-0.1759, 1.2124, -0.0396)), dot(d, float3(-0.1523, -0.2556, 1.4035)));
    // The fit loses the weak channels of a dark, strong colour, such as cloud over lava.
    float3 share = light / max(max(light.r, max(light.g, light.b)), 0.0000001);
    o = max(o, share * share * (0.8 * max(o.r, max(o.g, o.b))));
    return pow(clamp(o, 0.0, 1.0), float3(0.45455, 0.45455, 0.45455));
}
