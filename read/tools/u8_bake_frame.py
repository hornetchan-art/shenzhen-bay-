#!/usr/bin/env python3
"""Bake the water SUV (u8_car.fbx) into the same frame as the other own cars.

The Hunyuan/Blender export stored the geometry as x=width, y=length (nose +y),
z=-height in 0.1 mm units behind a Model node with Lcl Rotation X=90 and
Lcl Scaling 0.01. Unity imported that nose-backwards and the wheel-spin
shader's axle frame disagreed with the mesh; three rounds of runtime
"rotate 180" (night9/night10) never landed (lan 2027-01-01).

This rewrites the FBX binary in place: Vertices (x,y,z)->(x,-z,y)/100 and
Normals (x,y,z)->(x,-z,y), Model Lcl Rotation -> 0, Lcl Scaling -> 1.
Result: x width, y height, z length with nose +z, centimetres, identity
node -- exactly like bayspeed_car.fbx. Polygons, UVs, material slots
(Material_0 / GlassTint / wheelspin_f / wheelspin_r / CockpitDark) and
connections are preserved; only the two arrays and the node transform
change. Readback after baking: 220 x 183.3 x 474.3 cm, wheelspin_f face
centroid z +153 cm, wheelspin_r z -142 cm (CarChoice.WheelAxles[2] =
front 1.534 m, rear 1.422 m, hub 0.394 m).

Usage: python3 read/tools/u8_bake_frame.py [path/to/u8_car.fbx]
Idempotent guard: refuses if the geometry is already y-up (height < length
on z), so it cannot double-bake.
"""
import struct, sys, zlib

class Node:
    __slots__ = ('name', 'props', 'children')
    def __init__(s, name, props, children):
        s.name, s.props, s.children = name, props, children

def parse(data):
    ver = struct.unpack_from('<I', data, 23)[0]
    assert ver < 7500, 'only FBX < 7500 (32-bit node offsets) supported'
    def rec(off, limit):
        out = []
        while off < limit:
            end, nprop, _plen = struct.unpack_from('<III', data, off)
            if end == 0:
                return out, off + 13
            nlen = data[off + 12]
            name = data[off + 13:off + 13 + nlen].decode('utf8')
            p = off + 13 + nlen
            props = []
            for _ in range(nprop):
                t = chr(data[p]); p += 1
                if t == 'Y': v = struct.unpack_from('<h', data, p)[0]; p += 2
                elif t == 'C': v = data[p]; p += 1
                elif t == 'I': v = struct.unpack_from('<i', data, p)[0]; p += 4
                elif t == 'F': v = struct.unpack_from('<f', data, p)[0]; p += 4
                elif t == 'D': v = struct.unpack_from('<d', data, p)[0]; p += 8
                elif t == 'L': v = struct.unpack_from('<q', data, p)[0]; p += 8
                elif t in ('S', 'R'):
                    ln = struct.unpack_from('<I', data, p)[0]; p += 4
                    v = data[p:p + ln]; p += ln
                    if t == 'S': v = v.decode('utf8')
                elif t in 'fdilbc':
                    ln, enc, clen = struct.unpack_from('<III', data, p); p += 12
                    raw = data[p:p + clen]; p += clen
                    if enc: raw = zlib.decompress(raw)
                    fmt = {'f': 'f', 'd': 'd', 'i': 'i', 'l': 'q', 'b': 'b', 'c': 'b'}[t]
                    v = (enc, list(struct.unpack('<%d%s' % (ln, fmt),
                                                  raw[:ln * struct.calcsize(fmt)])))
                else:
                    raise Exception('unknown property type ' + t)
                props.append((t, v))
            children = rec(p, end)[0] if p < end else []
            out.append(Node(name, props, children))
            off = end
        return out, off
    roots, topend = rec(27, len(data))
    return ver, roots, data[topend:]

def enc_prop(t, v):
    if t == 'Y': return b'Y' + struct.pack('<h', v)
    if t == 'C': return b'C' + bytes([v])
    if t == 'I': return b'I' + struct.pack('<i', v)
    if t == 'F': return b'F' + struct.pack('<f', v)
    if t == 'D': return b'D' + struct.pack('<d', v)
    if t == 'L': return b'L' + struct.pack('<q', v)
    if t == 'S':
        b = v.encode('utf8'); return b'S' + struct.pack('<I', len(b)) + b
    if t == 'R': return b'R' + struct.pack('<I', len(v)) + v
    enc, arr = v
    fmt = {'f': 'f', 'd': 'd', 'i': 'i', 'l': 'q', 'b': 'b', 'c': 'b'}[t]
    raw = struct.pack('<%d%s' % (len(arr), fmt), *arr)
    if enc: raw = zlib.compress(raw, 6)
    return t.encode() + struct.pack('<III', len(arr), enc, len(raw)) + raw

def write(ver, roots, footer):
    def node_bytes(n, off):
        props = b''.join(enc_prop(t, v) for t, v in n.props)
        name = n.name.encode('utf8')
        hdr = 13 + len(name) + len(props)
        child_off, chunks = off + hdr, []
        for c in n.children:
            b = node_bytes(c, child_off); chunks.append(b); child_off += len(b)
        body = b''.join(chunks) + (b'\x00' * 13 if n.children else b'')
        return struct.pack('<III', off + hdr + len(body), len(n.props),
                           len(props)) + bytes([len(name)]) + name + props + body
    out = b'Kaydara FBX Binary  \x00\x1a\x00' + struct.pack('<I', ver)
    off = len(out)
    for n in roots:
        b = node_bytes(n, off); out += b; off += len(b)
    return out + b'\x00' * 13 + footer

def walk(nodes):
    for n in nodes:
        yield n
        yield from walk(n.children)

def main():
    path = sys.argv[1] if len(sys.argv) > 1 else 'Assets/Resources/u8_car.fbx'
    data = open(path, 'rb').read()
    ver, roots, footer = parse(data)
    verts = next(n for n in walk(roots) if n.name == 'Vertices')
    arr = verts.props[0][1][1]
    size = [max(arr[a::3]) - min(arr[a::3]) for a in range(3)]
    if size[1] < size[2]:
        sys.exit(f'already y-up (size {size}); refusing to double-bake')
    for n in walk(roots):
        if n.name in ('Vertices', 'Normals'):
            t, (enc, a) = n.props[0]
            s = 0.01 if n.name == 'Vertices' else 1.0
            out = []
            for i in range(0, len(a), 3):
                x, y, z = a[i], a[i + 1], a[i + 2]
                out += [x * s, -z * s, y * s]
            n.props[0] = (t, (enc, out))
        if n.name == 'P' and n.props and n.props[0][1] in ('Lcl Rotation', 'Lcl Scaling'):
            vals = [0.0, 0.0, 0.0] if n.props[0][1] == 'Lcl Rotation' else [1.0, 1.0, 1.0]
            for k in range(3):
                n.props[4 + k] = ('D', vals[k])
    open(path, 'wb').write(write(ver, roots, footer))
    print(f'baked {path}: geometry now x=width y=height z=length(nose +z), cm, identity node')

if __name__ == '__main__':
    main()
