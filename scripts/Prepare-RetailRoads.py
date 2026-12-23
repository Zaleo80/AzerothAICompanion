"""Prepare Retail-only road candidates from a pinned, offline Mainline terrain snapshot."""
import collections
import csv
import hashlib
import io
import json
import pathlib
import struct
import sys
import zipfile

root = pathlib.Path(sys.argv[1])
vendor = pathlib.Path(__file__).resolve().parents[1] / 'vendor' / 'retail'
# Reproduce the reviewed grid without changing the source retrieval times.
# A new Mainline build needs a separate review of terrain, art and coordinate frames.
client = 'Retail/12.1.7/71586'
target = vendor / 'roads-37.json'
reviewed = json.loads(target.read_text(encoding='utf-8'))
if reviewed['client'] != client or reviewed['mapId'] != 37 or reviewed['texture'] != 187100:
    raise ValueError('Wrong Retail road manifest')
receipts = {s['file']: s for s in reviewed['sources']}
sources = []

def read(file_id, suffix):
    file = root / f'{file_id}.{suffix}'
    if not 0 < file.stat().st_size <= 16_777_216:
        raise ValueError(file)
    data = file.read_bytes()
    receipt = receipts[file_id]
    if hashlib.sha256(data).hexdigest() != receipt['sha256']:
        raise ValueError(f'Unexpected Retail input {file_id}')
    sources.append(receipt)
    return data

from RetailTerrainChunks import chunks, alpha

def paving(chunk, textures):
    layers = chunks(chunk)
    values = list(struct.iter_unpack('<4I', layers['MCLY'][0]))
    # Elwynn cobblestone. Only the exact reviewed diffuse texture is accepted.
    if not any(textures[v[0]] == 187100 for v in values):
        return
    weights = [255 if textures[values[0][0]] == 187100 else 0] * 4096
    for index, flags, offset, _ in values[1:]:
        if not flags & 256:
            return
        mask = alpha(layers['MCAL'][0][offset:], flags & 512)
        road = textures[index] == 187100
        weights = [w * (255-a) // 255 + (a if road else 0) for w,a in zip(weights,mask)]
    for y in range(8):
        for x in range(8):
            start = y*512 + x*8
            if sum(sum(weights[i:i+8]) for i in range(start,start+512,64)) >= 64*135:
                yield x,y

wdt = chunks(read(775971, 'wdt'))
if not struct.unpack_from('<I',wdt['MPHD'][0])[0] & 8:
    raise ValueError('Unsupported alpha layout')
step = 100/24
cells = {}
blocked = set()
with zipfile.ZipFile(vendor/'references.zip') as archive:
    table = csv.DictReader(io.StringIO(archive.read('UiMapAssignment.csv').decode('utf-8-sig')))
    frames = {tuple(float(r['Region_'+str(i)]) for i in (0,1,3,4)) for r in table
              if r['UiMapID']=='37' and r['MapID']=='0' and r['UiMin_0']=='0' and r['UiMax_0']=='1'}
    (south,east,north,west), = frames

for ty in range(48,52):
    for tx in range(29,36):
        terrain, obj, _, tex = struct.unpack_from('<4I', wdt['MAID'][0], (ty*64+tx)*32)
        base = chunks(read(terrain,'adt'))
        art = chunks(read(tex,'adt'))
        models = chunks(read(obj,'adt'))
        textures = [v for v, in struct.iter_unpack('<I',art['MDID'][0])]
        water = base['MH2O'][0] if base['MH2O'] else bytes(3072)
        for group in models['MODF']:
            for offset in range(0,len(group),64):
                x,_,y,x2,_,y2 = struct.unpack_from('<6f',group,offset+32)
                if not 0 < x <= x2 < 35000 or not 0 < y <= y2 < 35000:
                    raise ValueError('Invalid structure bounds')
                for i in range(int(x/step),int(x2/step)+1):
                    for j in range(int(y/step),int(y2/step)+1):
                        blocked.add((i,j))
        for group in models['MDDF']:
            for offset in range(0,len(group),36):
                x,_,y = struct.unpack_from('<3f',group,offset+8)
                blocked.add((int(x/step),int(y/step)))
        for k,(mc,paint) in enumerate(zip(base['MCNK'], art['MCNK'], strict=True)):
            flags,cx,cy = struct.unpack_from('<III',mc)
            wx,wy,z = struct.unpack_from('<3f',mc,104)
            if (cy*16+cx != k or abs(wx-(4096-ty*128-cy*8)*step)>.02
                    or abs(wy-(4096-tx*128-cx*8)*step)>.02):
                raise ValueError('Wrong tile placement')
            if struct.unpack_from('<I',water,k*12+4)[0]:
                continue
            if any(mc[20:28] if flags & 65536 else mc[60:62]):
                continue
            heights = struct.unpack('<145f',chunks(mc[128:])['MCVT'][0])
            for x,y in paving(paint,textures):
                i,j = tx*128+cx*8+x,ty*128+cy*8+y
                if not (east < (4095.5-i)*step < west and south < (4095.5-j)*step < north):
                    continue
                p = y*17+x
                corners = [heights[p+q] for q in (0,1,17,18,9)]
                if max(corners)-min(corners) <= 2.5:
                    cells[i,j] = round((heights[p+9]+z)*100)

for key in blocked:
    cells.pop(key,None)
payload = dict(client=client,mapId=37,gameMap=0,frame=[south,east,north,west],
               texture=187100,sources=sources,cells=sorted([x,y,h] for (x,y),h in cells.items()))
if not cells:
    raise ValueError('No roads')
if reviewed['frame'] != payload['frame'] or reviewed['sources'] != sources:
    raise ValueError('Retail frame or source list changed')
encoded = json.dumps(payload, separators=(',', ':')).encode('utf-8')
if target.read_bytes() != encoded:
    target.write_bytes(encoded)
print(hashlib.sha256(encoded).hexdigest().upper())
print(len(cells),'candidate cells')
