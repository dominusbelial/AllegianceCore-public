using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>What a body in the sky needs to draw itself. View and projection are the sky's own: the viewer stands at
/// the origin and the far plane is far away.</summary>
/// <param name="Glimpse">SU1 — a still picture of another sector, seen through an aleph: nothing of the sector around the viewer
/// may show in it.</param>
/// <param name="SunSeen">SK3B — how much of the sun the planet leaves uncovered, 0..1. Its glow goes with it.</param>
public readonly record struct SkyDraw(Matrix View, Matrix Projection, SectorLook Look, SkyLight? Light, bool Glimpse = false, float SunSeen = 1f);
