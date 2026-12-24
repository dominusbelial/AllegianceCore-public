#!/usr/bin/env python3
"""WN1 winding tests for make_pack.write_mdl. No game data, made-up shapes only.

Run with one command from the repo root (numpy only, no OpenImageIO needed):

    .scratch/venv/bin/python tools/dw1-wear-proof/test_make_pack_winding.py

Checks:
- a hard-edged cube, a smoothed cube, a thin plate and a sphere all come out clockwise
  seen from outside (native winding) with no unclear triangles;
- the pre-WN1 rule (first corner's normal only) misjudges a triangle whose first corner
  has a misleading normal while the other two are right — the new rule gets it right;
- a triangle whose three normals sum to near zero is judged by the glTF front
  (counter-clockwise), and counted;
- shapes the old rule already judged correctly produce byte-identical output, with the
  same vertex positions and texture coordinates.
"""
import contextlib
import importlib.util
import io
import pathlib
import struct
import sys
import tempfile
import types
import unittest

import numpy as np

# make_pack imports OpenImageIO at module load; the winding code never uses it.
sys.modules.setdefault("OpenImageIO", types.ModuleType("OpenImageIO"))
_spec = importlib.util.spec_from_file_location("make_pack", pathlib.Path(__file__).parent / "make_pack.py")
make_pack = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(make_pack)

TOKEN_END, TOKEN_LIST, TOKEN_APPLY, TOKEN_BINARY, TOKEN_IMPORT = 0, 5, 6, 7, 9


def write_mdl_old(path, meshes, stem):
    """The pre-WN1 write_mdl, kept here to show the old rule fails and that shapes it
    judged correctly still give the same bytes. Verbatim copy of the original logic."""
    text = lambda s: (s.encode() + b"\0").ljust((len(s) + 4) & ~3, b"\0")
    u = lambda *v: struct.pack(f"<{len(v)}I", *v)
    imports = [(0, "MeshGeo"), (0, "TextureGeo"), (1, stem), (0, "GroupGeo")]
    out = [u(0xDEBADF00, 0x10000, 2, len(imports), 1, 0), text("model"), text(stem)]
    out += [u(ns) + text(label) for ns, label in imports]
    out += [text("object"), u(0)]
    chunks = []
    for position, normal, uv, tris in meshes:
        # Native winding is clockwise seen from outside.
        cross = np.cross(position[tris[:, 1]] - position[tris[:, 0]], position[tris[:, 2]] - position[tris[:, 0]])
        flip = (cross * normal[tris[:, 0]]).sum(1) > 0
        tris = np.where(flip[:, None], tris[:, ::-1], tris)
        vertices = np.concatenate([position, uv, normal], 1).astype("<f4")
        for start in range(0, len(tris), 21000):
            used, index = np.unique(tris[start:start + 21000], return_inverse=True)
            chunks.append((vertices[used], index.reshape(-1).astype("<u2")))
    out += [u(TOKEN_LIST, len(chunks))]
    for vertices, index in chunks:
        out += [u(TOKEN_IMPORT, 2, TOKEN_IMPORT, 0, TOKEN_BINARY, len(vertices), len(index)), vertices.tobytes(), index.tobytes(),
                u(TOKEN_IMPORT, 1, TOKEN_APPLY, TOKEN_END)]
    out += [u(TOKEN_IMPORT, 3, TOKEN_APPLY, TOKEN_END)]
    path.write_bytes(b"".join(out))


def parse_mdl(path):
    """Read back the chunk list write_mdl produces: per chunk (vertices Nx8 [pos|uv|normal], tris Mx3)."""
    data = path.read_bytes()
    off = 0

    def u32(n=1):
        nonlocal off
        v = struct.unpack_from(f"<{n}I", data, off)
        off += 4 * n
        return v

    def string():
        nonlocal off
        end = data.index(b"\0", off)
        s = data[off:end].decode()
        off += (len(s) + 4) & ~3
        return s

    magic = u32(6)
    assert magic[0] == 0xDEBADF00
    assert string() == "model"
    stem = string()
    for _ in range(magic[3]):
        u32()
        string()
    assert string() == "object"
    u32()
    token, n_chunks = u32(2)
    assert token == TOKEN_LIST
    chunks = []
    for _ in range(n_chunks):
        head = u32(7)
        assert head[0] == TOKEN_IMPORT and head[1] == 2 and head[2] == TOKEN_IMPORT and head[3] == 0
        assert head[4] == TOKEN_BINARY
        n_v, n_i = head[5], head[6]
        vertices = np.frombuffer(data, "<f4", n_v * 8, off).reshape(n_v, 8)
        off += n_v * 32
        index = np.frombuffer(data, "<u2", n_i, off).copy()
        off += n_i * 2
        assert u32(4) == (TOKEN_IMPORT, 1, TOKEN_APPLY, 0)
        chunks.append((vertices, index.reshape(-1, 3)))
    assert u32(4) == (TOKEN_IMPORT, 3, TOKEN_APPLY, 0)
    assert off == len(data)
    return stem, chunks


def triangles_of(chunks):
    """Per chunk: positions, normals, uv and triangles, with indices resolved."""
    out = []
    for vertices, tris in chunks:
        out.append((vertices[tris, 0:3], vertices[tris, 5:8], vertices[tris, 3:5], tris))
    return out


def count_counter_clockwise(chunks):
    """Number of non-degenerate triangles whose geometric normal agrees with the corner-normal
    average, i.e. counter-clockwise seen from outside (a hole for native)."""
    bad = 0
    for position, normal, _uv, _tris in chunks:
        cross = np.cross(position[:, 1] - position[:, 0], position[:, 2] - position[:, 0])
        outward = normal.mean(1)
        degenerate = np.linalg.norm(cross, axis=1) * np.linalg.norm(outward, axis=1) <= 1e-12
        bad += int(((~degenerate) & ((cross * outward).sum(1) > 0)).sum())
    return bad


def assert_clockwise_outside(testcase, meshes_chunks, note):
    """Every non-degenerate triangle must have its geometric normal opposing the corner-normal
    average, i.e. clockwise seen from the outside (native)."""
    checked = 0
    for position, normal, _uv, _tris in meshes_chunks:
        cross = np.cross(position[:, 1] - position[:, 0], position[:, 2] - position[:, 0])
        outward = normal.mean(1)
        degenerate = np.linalg.norm(cross, axis=1) * np.linalg.norm(outward, axis=1) <= 1e-12
        checked += int((~degenerate).sum())
    testcase.assertEqual(count_counter_clockwise(meshes_chunks), 0, f"{note}: counter-clockwise triangles seen from outside")
    testcase.assertGreater(checked, 0)


# --- shapes -----------------------------------------------------------------

def box(sx, sy, sz):
    """Axis-aligned box, per-face split normals, counter-clockwise seen from outside (glTF front)."""
    x, y, z = sx / 2, sy / 2, sz / 2
    faces = [((1, 0, 0), [(x, -y, -z), (x, y, -z), (x, y, z), (x, -y, z)]),
             ((-1, 0, 0), [(-x, -y, z), (-x, y, z), (-x, y, -z), (-x, -y, -z)]),
             ((0, 1, 0), [(-x, y, -z), (-x, y, z), (x, y, z), (x, y, -z)]),
             ((0, -1, 0), [(-x, -y, -z), (x, -y, -z), (x, -y, z), (-x, -y, z)]),
             ((0, 0, 1), [(-x, -y, z), (x, -y, z), (x, y, z), (-x, y, z)]),
             ((0, 0, -1), [(-x, -y, -z), (-x, y, -z), (x, y, -z), (x, -y, -z)])]
    position, normal, uv, tris = [], [], [], []
    for n, corners in faces:
        base = len(position)
        position += corners
        normal += [n] * 4
        uv += [(0, 0), (1, 0), (1, 1), (0, 1)]
        tris += [(base, base + 1, base + 2), (base, base + 2, base + 3)]
    return (np.array(position, float), np.array(normal, float), np.array(uv, float), np.array(tris, np.int64))


def hard_cube():
    return box(2, 2, 2)


def thin_plate():
    return box(2, 2, 0.01)


def smooth_cube():
    """Cube with shared corners and averaged (smoothed) normals; CCW seen from outside."""
    corners = [(-1, -1, -1), (1, -1, -1), (1, 1, -1), (-1, 1, -1),
               (-1, -1, 1), (1, -1, 1), (1, 1, 1), (-1, 1, 1)]
    faces = [(1, 2, 6, 5), (0, 4, 7, 3), (3, 7, 6, 2), (0, 1, 5, 4), (4, 5, 6, 7), (0, 3, 2, 1)]
    position = np.array(corners, float)
    normal = position / np.linalg.norm(position, axis=1, keepdims=True)
    uv = np.array([[(c[0] + 1) / 2, (c[2] + 1) / 2] for c in corners], float)
    tris = []
    for a, b, c, d in faces:
        tris += [(a, b, c), (a, c, d)]
    return position, normal, uv, np.array(tris, np.int64)


def sphere():
    """Icosahedron subdivided once; normals are the outward radius; CCW seen from outside."""
    t = (1 + 5 ** 0.5) / 2
    raw = [(-1, t, 0), (1, t, 0), (-1, -t, 0), (1, -t, 0),
           (0, -1, t), (0, 1, t), (0, -1, -t), (0, 1, -t),
           (t, 0, -1), (t, 0, 1), (-t, 0, -1), (-t, 0, 1)]
    raw = [np.array(v, float) / np.linalg.norm(v) for v in raw]
    faces = [(0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11),
             (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8),
             (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9),
             (4, 9, 5), (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1)]
    position = list(raw)

    def mid(a, b):
        m = (raw[a] + raw[b]) / 2
        position.append(m / np.linalg.norm(m))
        return len(position) - 1

    tris = []
    for a, b, c in faces:
        ab, bc, ca = mid(a, b), mid(b, c), mid(c, a)
        tris += [(a, ab, ca), (b, bc, ab), (c, ca, bc), (ab, bc, ca)]
    position = np.array(position, float)
    # The fixture must be valid glTF input: front = counter-clockwise seen from outside.
    for i, (a, b, c) in enumerate(tris):
        cross = np.cross(position[b] - position[a], position[c] - position[a])
        if (cross * (position[a] + position[b] + position[c])).sum() < 0:
            tris[i] = (a, c, b)
    uv = np.array([[(np.arctan2(p[2], p[0]) / (2 * np.pi)) + 0.5, np.arccos(p[1]) / np.pi] for p in position], float)
    return position, position / np.linalg.norm(position, axis=1, keepdims=True), uv, np.array(tris, np.int64)


def misleading_triangle():
    """One triangle, CCW seen from +Z (valid glTF front), whose first corner's normal points
    the wrong way (-Z) while the other two are right (+Z). Sharp-edge case in miniature."""
    position = np.array([(0, 0, 0), (1, 0, 0), (0, 1, 0)], float)
    normal = np.array([(0, 0, -1), (0, 0, 1), (0, 0, 1)], float)
    uv = np.array([(0, 0), (1, 0), (0, 1)], float)
    return position, normal, uv, np.array([(0, 1, 2)], np.int64)


def ambiguous_triangle():
    """A triangle whose three normals sum to zero: the glTF front (counter-clockwise) decides."""
    position = np.array([(0, 0, 0), (1, 0, 0), (0, 1, 0)], float)
    normal = np.array([(1, 0, 0), (-1, 0, 0), (0, 0, 0)], float)
    uv = np.array([(0, 0), (1, 0), (0, 1)], float)
    return position, normal, uv, np.array([(0, 1, 2)], np.int64)


SHAPES = {"hard cube": hard_cube, "thin plate": thin_plate, "smooth cube": smooth_cube, "sphere": sphere}


class WindingTest(unittest.TestCase):
    def run_write(self, mesh, writer, stem="unit"):
        with tempfile.TemporaryDirectory() as tmp:
            path = pathlib.Path(tmp) / f"{stem}.mdl"
            log = io.StringIO()
            with contextlib.redirect_stdout(log):
                writer(path, [mesh], stem)
            return path.read_bytes(), log.getvalue()

    def test_shapes_come_out_clockwise(self):
        for name, build in SHAPES.items():
            with self.subTest(name):
                _bytes, log = self.run_write(build(), make_pack.write_mdl)
                _, chunks = parse_mdl(_path_like(_bytes))
                assert_clockwise_outside(self, triangles_of(chunks), name)
                self.assertIn("flipped 12 to clockwise" if name in ("hard cube", "thin plate") else "flipped", log)
                self.assertIn(" 0 of them on the input's word", log)

    def test_old_rule_misjudges_misleading_triangle(self):
        mesh = misleading_triangle()
        old_bytes, _ = self.run_write(mesh, write_mdl_old)
        new_bytes, log = self.run_write(mesh, make_pack.write_mdl)
        self.assertNotEqual(old_bytes, new_bytes, "the fix must change this shape")
        _, old_chunks = parse_mdl(_path_like(old_bytes))
        _, new_chunks = parse_mdl(_path_like(new_bytes))
        self.assertEqual(count_counter_clockwise(triangles_of(old_chunks)), 1,
                         "the old first-corner rule must fail this triangle (the hole)")
        self.assertEqual(count_counter_clockwise(triangles_of(new_chunks)), 0,
                         "the new three-corner rule must get it right")
        self.assertIn("flipped 1 to clockwise", log)

    def test_old_rule_passes_the_other_shapes(self):
        # The brief: the old code must fail at least the misleading triangle. These four it judges right.
        for name, build in SHAPES.items():
            with self.subTest(name):
                mesh = build()
                old_bytes, _ = self.run_write(mesh, write_mdl_old)
                _, old_chunks = parse_mdl(_path_like(old_bytes))
                assert_clockwise_outside(self, triangles_of(old_chunks), f"old rule on {name}")

    def test_ambiguous_trusts_the_input_front(self):
        mesh = ambiguous_triangle()
        out, flipped, unclear = make_pack.orient_winding(mesh[0], mesh[1], mesh[3])
        self.assertTrue(np.array_equal(out, mesh[3][:, ::-1]), "counter-clockwise in glTF is clockwise for native")
        self.assertEqual((flipped, unclear), (1, 1))

    def test_counts_are_printed(self):
        _bytes, log = self.run_write(hard_cube(), make_pack.write_mdl)
        self.assertIn("12 triangles, flipped 12 to clockwise, 0 of them on the input's word", log)

    def test_same_bytes_for_shapes_already_judged_right(self):
        for name, build in SHAPES.items():
            with self.subTest(name):
                mesh = build()
                old_bytes, _ = self.run_write(mesh, write_mdl_old)
                new_bytes, _ = self.run_write(mesh, make_pack.write_mdl)
                self.assertEqual(old_bytes, new_bytes, f"{name}: bytes changed although no triangle was misjudged")
                # Positions, texture coordinates and layout stay as they were.
                _, old_chunks = parse_mdl(_path_like(old_bytes))
                _, new_chunks = parse_mdl(_path_like(new_bytes))
                for (ov, ot), (nv, nt) in zip(old_chunks, new_chunks):
                    self.assertTrue(np.array_equal(ov, nv))
                    self.assertTrue(np.array_equal(ot, nt))


class _BytesPath:
    """Minimal pathlib.Path stand-in so parse_mdl can read in-memory bytes."""

    def __init__(self, data):
        self._data = data

    def read_bytes(self):
        return self._data


def _path_like(data):
    return _BytesPath(data)


if __name__ == "__main__":
    unittest.main(verbosity=2)
