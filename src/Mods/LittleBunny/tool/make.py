#!/usr/bin/env python3
"""Makes an animal's files for the game from one GLB exported from a modelling tool.

    make.py <exported.glb> <output folder> <file prefix> <texture name> [scale]

    make.py rabbit_wild.glb  ../assets/game/animals rabbit       rabbit 1.25
    make.py rabbit_white.glb ../assets/game/animals mountainHare mohare 1.25

The game keeps an animal as the original did, one file per part (settings/animals.xml names them):
<prefix>_model.glb the skeleton, <prefix>.glb the mesh, and one file per clip: <prefix>_idle.glb, <prefix>_run.glb and
<prefix>_die.glb. The clips are taken by name from the export (CLIPS below). The texture is not embedded: the mesh
names the file <texture name>.png, which lies beside it.

What it changes in the model, in the data itself (the game refuses scaled bones):
- a half turn about the up axis: the game's animals face -Z, a model made facing +Z walks backwards without it;
- the scale: a point p becomes s*C*p with C = diag(-1, 1, -1), a rigid transform (A, t) becomes (C A C, s*C*t);
- an exporter's rounding of a bone scale of 1 and the scale keys (all 1) are dropped.
Each file holds only the data its part uses.
"""
import copy, json, os, struct, sys

CLIPS = (('idle', 'idle-loop'), ('run', 'hop-loop'), ('die', 'death'))
COMPONENTS = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}
SIZES = {5120: 1, 5121: 1, 5122: 2, 5123: 2, 5125: 4, 5126: 4}


def main(src, out, prefix, texture, scale=1.0):
    data = open(src, 'rb').read()
    n = struct.unpack('<I', data[12:16])[0]
    j = json.loads(data[20:20 + n])
    length = struct.unpack('<I', data[20 + n:24 + n])[0]
    b = bytearray(data[28 + n:28 + n + length])
    acc, views = j['accessors'], j['bufferViews']

    def span(i):
        a = acc[i]; v = views[a['bufferView']]; k = COMPONENTS[a['type']]
        return v.get('byteOffset', 0) + a.get('byteOffset', 0), v.get('byteStride', SIZES[a['componentType']] * k), k, a['count']

    done = set()

    def edit(i, f):
        if i in done: return
        done.add(i)
        assert acc[i]['componentType'] == 5126
        o, stride, k, count = span(i)
        for x in range(count):
            struct.pack_into('<%df' % k, b, o + stride * x, *f(struct.unpack_from('<%df' % k, b, o + stride * x)))

    point = lambda p: (-scale * p[0], scale * p[1], -scale * p[2])
    direction = lambda p: (-p[0], p[1], -p[2]) + tuple(p[3:])
    quaternion = lambda q: (-q[0], q[1], -q[2], q[3])

    def matrix(m):  # column-major: a rotation entry (row r, column c) times c_r*c_c, the translation as a point
        m = list(m); c = (-1, 1, -1)
        for col in range(3):
            for row in range(3): m[col * 4 + row] *= c[row] * c[col]
        m[12], m[13], m[14] = point(m[12:15])
        return m

    for m in j['meshes']:
        for p in m['primitives']:
            at = p['attributes']
            edit(at['POSITION'], point)
            a = acc[at['POSITION']]; lo, hi = point(a['min']), point(a['max'])
            a['min'] = [min(x, y) for x, y in zip(lo, hi)]; a['max'] = [max(x, y) for x, y in zip(lo, hi)]
            edit(at['NORMAL'], direction)
            if 'TANGENT' in at: edit(at['TANGENT'], direction)
    for s in j['skins']: edit(s['inverseBindMatrices'], matrix)
    for node in j['nodes']:
        assert 'matrix' not in node and all(abs(x - 1) < 1e-4 for x in node.get('scale', [1, 1, 1])), 'a scaled node'
        node.pop('scale', None)
        if 'translation' in node: node['translation'] = list(point(node['translation']))
        if 'rotation' in node: node['rotation'] = list(quaternion(node['rotation']))
    for a in j['animations']:
        a['channels'] = [c for c in a['channels'] if c['target']['path'] != 'scale']
        used = sorted({c['sampler'] for c in a['channels']})
        a['samplers'] = [a['samplers'][s] for s in used]
        for c in a['channels']:
            c['sampler'] = used.index(c['sampler'])
            o = a['samplers'][c['sampler']]['output']
            if c['target']['path'] == 'translation': edit(o, point)
            elif c['target']['path'] == 'rotation': edit(o, quaternion)
    j['images'] = [{'uri': texture + '.png', 'name': texture}]
    j['textures'] = [{'source': 0}]
    j.pop('samplers', None)
    for m in j['materials']:
        m.pop('normalTexture', None)  # the animals' shader reads no normal map
        m['pbrMetallicRoughness']['baseColorTexture'] = {'index': 0}

    def write(name, clip, mesh):
        g = copy.deepcopy(j)
        g['animations'] = [a for a in g['animations'] if a['name'] == clip]
        if clip and not g['animations']: sys.exit(f'{src}: no clip named {clip}')
        if not g['animations']: del g['animations']
        if not mesh:
            for node in g['nodes']: node.pop('mesh', None)
            for key in ('meshes', 'materials', 'textures', 'images'): g.pop(key, None)
        used = []

        def use(i):
            if i not in used: used.append(i)
            return used.index(i)

        for m in g.get('meshes', []):
            for p in m['primitives']:
                p['attributes'] = {k: use(v) for k, v in p['attributes'].items()}
                if 'indices' in p: p['indices'] = use(p['indices'])
        for s in g['skins']: s['inverseBindMatrices'] = use(s['inverseBindMatrices'])
        for a in g.get('animations', []):
            for s in a['samplers']: s['input'] = use(s['input']); s['output'] = use(s['output'])
        kept, new_views, new_acc = bytearray(), [], []
        for i in used:
            a = dict(acc[i]); o, stride, k, count = span(i); size = SIZES[a['componentType']] * k
            kept += b'\0' * (-len(kept) % 4)
            new_views.append({'buffer': 0, 'byteOffset': len(kept), 'byteLength': size * count})
            for x in range(count): kept += b[o + stride * x:o + stride * x + size]
            a['bufferView'] = len(new_views) - 1; a.pop('byteOffset', None)
            new_acc.append(a)
        kept += b'\0' * (-len(kept) % 4)
        g['accessors'], g['bufferViews'], g['buffers'] = new_acc, new_views, [{'byteLength': len(kept)}]
        text = json.dumps(g, separators=(',', ':')).encode(); text += b' ' * (-len(text) % 4)
        body = struct.pack('<II', len(text), 0x4E4F534A) + text + struct.pack('<II', len(kept), 0x004E4942) + bytes(kept)
        with open(os.path.join(out, name), 'wb') as f: f.write(struct.pack('<III', 0x46546C67, 2, 12 + len(body)) + body)

    os.makedirs(out, exist_ok=True)
    write(prefix + '_model.glb', None, False)
    write(prefix + '.glb', None, True)
    for part, clip in CLIPS: write(f'{prefix}_{part}.glb', clip, False)


if __name__ == '__main__':
    if len(sys.argv) < 5: sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4], float(sys.argv[5]) if len(sys.argv) > 5 else 1.0)
