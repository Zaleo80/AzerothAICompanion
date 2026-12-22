"""Revalidate fixed display POIs against pinned public client tables; never certify terrain."""
import copy
import csv
import hashlib
import json
import math
from pathlib import Path
import sys
import time

root=Path(__file__).resolve().parent.parent
source=Path(sys.argv[1]).resolve()
build='71309'
baseline='71139'
out=root/'vendor/travel/build-71309'
out.mkdir(parents=True,exist_ok=True)
files={}
sources=[]
tables={}
for table in ['UiMap','UiMapAssignment','TaxiPathNode','AreaTrigger']:
    versions={}
    for version in [baseline,build]:
        candidate=source/f'{table}-{version}.csv'
        if not candidate.exists():
            candidate=root/f'vendor/maps/{table}-1.60.1.{version}.csv' if version==baseline else source/f'{table}.csv'
        raw=candidate.read_bytes()
        if not raw or raw.lstrip().startswith(b'<'):raise ValueError('Expected public CSV source')
        versions[version]=raw
        path=out/f'{table}-{version}.csv'
        path.write_bytes(raw)
        relative=path.relative_to(root).as_posix()
        sha=hashlib.sha256(raw).hexdigest();files[relative]=sha
        sources.append(dict(title=f'{table} · Forever {version}',url=f'https://wago.tools/db2/{table}/csv?build=1.60.1.{version}',sha256=sha,file=relative))
    # This review certifies unchanged table records only. Changed tables need a new
    # record-level review rather than silently inheriting reference identities/access.
    if versions[baseline]!=versions[build]:raise ValueError(f'{table} changed; a record-level review is required')
    tables[table]=list(csv.DictReader(versions[build].decode('utf-8-sig').splitlines()))

for name in ['UiMap','UiMapAssignment']:
    if (root/f'vendor/maps/{name}-1.60.1.71139.csv').read_bytes()!=(out/f'{name}-71309.csv').read_bytes():
        raise ValueError('Bundled display frames differ from reviewed current source')

travel=json.loads((root/'vendor/local-navigation/travel.json').read_text(encoding='utf-8'))
fixed=json.loads((root/'vendor/travel/map-points.json').read_text(encoding='utf-8'))
frames=json.loads((root/'vendor/local-navigation/frames.json').read_text(encoding='utf-8'))
nodes={node['id']:node for node in travel['nodes']}
points=[];evidence=[]
def distance(a,b):
    return math.hypot(a[1]-b[1],a[2]-b[2]) if a[0]==b[0] else math.inf

for original in travel['mapPoints']+fixed['points']:
    point=copy.deepcopy(original)
    frame=next(f for f in frames if f['id']==point['mapId'])
    node=next((n for n in travel['nodes'] if n.get('mode')=='Tram' and n.get('mapId')==point['mapId']),None) if point['category']=='Tram' else nodes.get(point['id'])
    # Portal landmark positions are the source's entrance, not its older landing.
    p=node['position'] if node else dict(map=frame['map'],x=frame['maxX']-point['y']*(frame['maxX']-frame['minX']),y=frame['maxY']-point['x']*(frame['maxY']-frame['minY']))
    expected=(p['map'],p['x'],p['y'])
    if point['category'] in ['Boat','Zeppelin']:
        routes={int(edge['id'].split(':')[2]) for edge in travel['edges'] if edge['from']==point['id'] and edge['id'].startswith('spf:route:')}
        candidates=[(row,(int(row['ContinentID']),float(row['Loc_0']),float(row['Loc_1']))) for row in tables['TaxiPathNode'] if int(row['PathID']) in routes and int(row['Flags'])&2]
        table='TaxiPathNode';limit=75;role='Current passenger stop / mooring point; dry boarding surface is not certified'
    else:
        candidates=[(row,(int(row['ContinentID']),float(row['Pos_0']),float(row['Pos_1']))) for row in tables['AreaTrigger']]
        table='AreaTrigger';limit=1;role='Current public entrance threshold'
    row,position=min(candidates,key=lambda item:distance(expected,item[1]))
    if distance(expected,position)>limit:raise ValueError('No matching current transport entrance: '+point['id'])
    point['x']=(frame['maxY']-position[2])/(frame['maxY']-frame['minY'])
    point['y']=(frame['maxX']-position[1])/(frame['maxX']-frame['minX'])
    if not (0<=point['x']<=1 and 0<=point['y']<=1):raise ValueError('Entrance outside its retained sourced region')
    point['source']='Forever reference · reviewed transport landmarks'
    point['sourceUrl']=f'https://wago.tools/db2/{table}/csv?build=1.60.1.{build}'
    points.append(point)
    evidence.append(dict(poiId=point['id'],table=table,recordId=row['ID'],role=role,sourceUrl=point['sourceUrl']))

for name in ['vendor/local-navigation/travel.json','vendor/local-navigation/frames.json','vendor/travel/map-points.json','vendor/maps/hierarchy.json']:
    files[name]=hashlib.sha256((root/name).read_bytes()).hexdigest()
review=dict(clientKey='Forever/1.60.1/71309',referenceClientKey='Forever/1.60.1/71139',reviewedAt=int(time.time()),
            unchangedDisplayFrames=True,terrainVerified=False,sources=sources,verifiedFiles=files,points=points,evidence=evidence)
(root/'vendor/travel/reviewed-map-points.json').write_text(json.dumps([review],indent=2,ensure_ascii=False)+'\n',encoding='utf-8')
print(f'Reviewed {len(points)} current-build transport POIs and unchanged display frames; native terrain remains unverified.')
