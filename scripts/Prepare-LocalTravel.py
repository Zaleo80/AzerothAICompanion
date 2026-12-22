"""Build-time, non-executing Lua table import for pinned current-client public travel endpoints."""
import csv
import hashlib
import json
import math
from pathlib import Path
import sys

root=Path(__file__).resolve().parent.parent
source=Path(sys.argv[1]).resolve()
pin='06c540a994c72d355e9caf27f7054fb67c7e37fa'
if hashlib.sha256((source.parent/'source.zip').read_bytes()).hexdigest() != 'ae2666cd939426d79e203f2cb95fbdbba221b4f26a9d6a8889a8d02559a08b68':
    raise ValueError('Pinned upstream source archive checksum mismatch')
sys.path.insert(0,str(source/'tools'))
from forever_tools.luadata import parse_tables  # noqa: E402

out=root/'vendor/local-navigation'
frames=[];seen=set()
for row in csv.DictReader((root/'vendor/maps/UiMapAssignment-1.60.1.71139.csv').open(encoding='utf-8-sig')):
    id=int(row['UiMapID']);m=int(row['MapID']);bounds=[float(row[k]) for k in ['Region_0','Region_1','Region_3','Region_4']]
    if id in seen or m not in (0,1,2991) or bounds[2]<=bounds[0] or bounds[3]<=bounds[1]:continue
    if any(float(row[k])!=v for k,v in [('UiMin_0',0),('UiMin_1',0),('UiMax_0',1),('UiMax_1',1)]):continue
    frames.append(dict(id=id,map=m,minX=bounds[0],minY=bounds[1],maxX=bounds[2],maxY=bounds[3]));seen.add(id)
(out/'frames.json').write_text(json.dumps(frames,separators=(',',':')))
tables,_=parse_tables((source/'Data/Taxi.lua').read_text(encoding='utf-8'))
nodes=[];edges=[]
for id,table in tables['ns.TaxiNodes'].keyed.items():
    node=table.keyed
    if node['map'] not in (0,1,2991):continue
    nodes.append(dict(id=f'spf:flight:{id}',name=node['name'],position={k:node[k] for k in ('map','x','y','z')},
                      accessToken=f'flight:{id}',classToken=node.get('class',''),faction=node.get('faction','Any')))
ids={node['id'] for node in nodes}
by_id={node['id']:node for node in nodes}
for i,table in enumerate(tables['ns.TaxiPaths'].array):
    row=table.keyed;a=f"spf:flight:{row['from']}";b=f"spf:flight:{row['to']}"
    if a not in ids or b not in ids:continue
    p=row['points'].array;distance=0
    for j in range(3,len(p),3):
        if p[j]==p[j-3]:distance+=math.hypot(p[j+1]-p[j-2],p[j+2]-p[j-1])
    # Older InFlight durations, spawn DBs and transport timetables are deliberately not imported.
    # Fare remains unknown until a current game quote or applicable sourced research supplies it.
    factions={by_id[n]['faction'] for n in (a,b)}-{'Any','Neutral'}
    if len(factions)>1:continue
    edges.append(dict(id=f'spf:flight-link:{i}',from_=a,to=b,mode='Flight',seconds=max(1,distance/32),costCopper=-1,
                      faction=next(iter(factions),'Any'),requirements=[f"flight:{row['from']}",f"flight:{row['to']}"]))
    edges[-1]['from']=edges[-1].pop('from_')
route_text=(source/'Data/Routes.lua').read_text(encoding='utf-8')
if 'wow_classic_beta 1.60.1.71139:' not in route_text:
    raise ValueError('Public transport endpoint build mismatch')
routes,_=parse_tables(route_text)
review_path=root/'vendor/travel/fixed-transport-review.json'
review=json.loads(review_path.read_text(encoding='utf-8'))
if review['clientKey']!='Forever/1.60.1/71139':raise ValueError('Transport applicability review build mismatch')
excluded_routes={entry['id'] for entry in review['excludedRoutes']}
route_source=f'https://github.com/cjber/shortest-path-forever/blob/{pin}/Data/Routes.lua'
portal_source=f'https://github.com/cjber/shortest-path-forever/blob/{pin}/Data/Portals.lua'
map_names={m['mapId']:m['name'] for m in json.loads((root/'vendor/maps/hierarchy.json').read_text())['maps']}
zone_tables,_=parse_tables((source/'Data/Zones.lua').read_text(encoding='utf-8'))
zone_cells,_=parse_tables((source/'Data/ZoneCells.lua').read_text(encoding='utf-8'))

def zone_at(point):
    grid=zone_cells['ns.ZoneCells'].keyed.get(point['map'])
    if grid is None:return None
    g=grid.keyed;column=math.floor(point['x']/64)-g['i0'];row=math.floor(point['y']/64)-g['j0']
    if column<0 or column>=len(g['columns'].array) or row<0:return None
    runs=[int(v) for v in g['columns'].array[column].split()]
    for zone,count in zip(runs[::2],runs[1::2]):
        if row<count:return zone or None
        row-=count
    return None

def frame_for(point):
    # Rectangle overlap never establishes region membership (for example Auberdine
    # also fits Felwood's artwork bounds). Use the pinned client zone raster first.
    region=zone_at(point)
    exact=next((f for f in frames if f['id']==region and f['map']==point['map']),None)
    if exact:return exact
    matches=[f for f in frames if f['map']==point['map'] and f['minX']<=point['x']<=f['maxX'] and f['minY']<=point['y']<=f['maxY']]
    # Duplicate region frames can name the same physical island. Prefer the one
    # represented by the bundled map hierarchy, without selecting overlapping zones.
    visible=[f for f in matches if f['id'] in map_names]
    if len(visible)==1:return visible[0]
    return matches[0] if len(matches)==1 else None

def distance(a,b):
    return math.hypot(a['x']-b['x'],a['y']-b['y']) if a['map']==b['map'] else math.inf

flight_nodes=list(nodes)
for node in flight_nodes:
    frame=frame_for(node['position'])
    if frame:node['mapId']=frame['id']
docks={}
for index,table in enumerate(routes['ns.Docks'].array,1):
    dock=table.keyed
    # A transport's water/air position is not a walking surface. Preserve the upstream
    # exact-build dry approach and its height; unsupported approaches remain unplotted.
    point=dock['walk'].keyed if 'walk' in dock else dock
    point={k:point[k] for k in ('map','x','y','z')}
    frame=frame_for(point)
    if frame is None:continue
    nearest=min(flight_nodes,key=lambda n:distance(n['position'],point))
    name=nearest['name'] if distance(nearest['position'],point)<=600 else map_names.get(frame['id'],f"Map {frame['id']}")
    docks[index]=dict(id=f'spf:dock:{index}',name=name,position=point,accessToken='',classToken='',faction='Any',
                      sourceUrl=route_source,mapId=frame['id'])

for route_id,table in routes['ns.Routes'].keyed.items():
    if route_id in excluded_routes:continue
    row=table.keyed;stops=[s.keyed for s in row['stops'].array];mode=row['kind'].title()
    if mode not in ('Boat','Zeppelin'):raise ValueError('Unknown public transport mode')
    faction=row.get('faction','Any')
    path=[dict(map=f.array[2],x=f.array[3],y=f.array[4]) for f in row['frames'].array]
    # Only current-build geometry and stop order are imported. Ignore all upstream
    # arrival/departure/period values, which incorporate older Classic server schedules.
    indices=[min(range(len(path)),key=lambda i:distance(path[i],routes['ns.Docks'].array[s['dock']-1].keyed)) for s in stops]
    lengths=[]
    for i,start in enumerate(indices):
        end=indices[(i+1)%len(indices)];j=start;yards=0
        while True:
            following=(j+1)%len(path)
            if path[j]['map']==path[following]['map']:yards+=distance(path[j],path[following])
            j=following
            if j==end:break
        lengths.append(yards)
    for i,stop in enumerate(stops):
        if stop['dock'] not in docks:continue
        dock=docks[stop['dock']]
        # A faction-specific boarding point cannot be made neutral by missing taxi access.
        dock['faction']=faction if dock['faction']=='Any' else dock['faction']
        dock['mode']=mode
        for hops in range(1,len(stops)):
            target=stops[(i+hops)%len(stops)]
            if target['dock'] not in docks:continue
            via=[docks[stops[(i+h)%len(stops)]['dock']]['name'] for h in range(1,hops) if stops[(i+h)%len(stops)]['dock'] in docks]
            # Universal planning estimates, never a live timetable: 30 yd/s cruise,
            # 60 s per intermediate stop and a 120 s boarding allowance per service.
            seconds=sum(lengths[(i+h)%len(stops)] for h in range(hops))/30+60*(hops-1)
            edges.append(dict(id=f'spf:route:{route_id}:{i}:{hops}',from_=dock['id'],to=docks[target['dock']]['id'],mode=mode,
                              seconds=max(1,seconds),boardingWaitSeconds=120,costCopper=0,faction=faction,requirements=[],sourceUrl=route_source,
                              viaNames=via,
                              notes='Public crossing; cruise and boarding times are estimates, not an observed schedule.'+(' Stay aboard via '+', '.join(via)+'.' if via else '')))
            edges[-1]['from']=edges[-1].pop('from_')
nodes.extend(docks.values())
points=[]
for dock in docks.values():
    outgoing=[e for e in edges if e['from']==dock['id']]
    if not outgoing:continue
    frame=frame_for(dock['position']);p=dock['position']
    destinations=list(dict.fromkeys(docks[int(e['to'].split(':')[-1])]['name']
                                   +(' (stay aboard via '+', '.join(e['viaNames'])+')' if e['viaNames'] else '') for e in outgoing))
    points.append(dict(id=dock['id'],mapId=frame['id'],name=dock['name']+(' boarding tower' if dock['mode']=='Zeppelin' else ' boarding dock'),
                       category=dock['mode'],x=(frame['maxY']-p['y'])/(frame['maxY']-frame['minY']),y=(frame['maxX']-p['x'])/(frame['maxX']-frame['minX']),
                       source='Forever reference · transport landmarks',sourceUrl=route_source,faction=dock['faction'],
                       notes='**Destinations from here:**\n\n'+'\n'.join('- **'+name+'**' for name in destinations)+'\n\nFare: **free**.'))

# Fixed portals: revalidate a reference landing against its opposite current-build
# threshold. Unpaired, unmapped or separately restricted portals remain unavailable.
portal_text=(source/'Data/Portals.lua').read_text(encoding='utf-8')
if 'CSV build 1.60.1.71139' not in portal_text:raise ValueError('Portal entrance build mismatch')
portals,_=parse_tables(portal_text)
portal_rows=[table.keyed for table in portals['ns.Portals'].array if table.keyed['kind']=='portal']
unmapped=[]
for index,table in enumerate(portals['ns.Portals'].array,1):
    row=table.keyed
    if row['kind']!='portal':continue
    p=row['from'].keyed;frame=frame_for(p)
    if frame is None:
        unmapped.append(dict(name=row['name'],physicalMap=p['map'],reason='No bundled display frame or native terrain.'))
        continue
    # Public capital portals retain the capital's sourced side, including their
    # outer threshold. Missing faction metadata never makes an enemy portal neutral.
    city=zone_tables['ns.Zones'].keyed.get(frame['id'])
    faction=row.get('faction') or (city.keyed.get('city') if city else None)
    if faction is None:
        faction=next((z.keyed['city'] for id,z in zone_tables['ns.Zones'].keyed.items()
                      if 'city' in z.keyed and row['name']=='Portal to '+map_names.get(id,'')),None)
    if faction is None:
        unmapped.append(dict(name=row['name'],physicalMap=p['map'],reason='Transport eligibility is unverified.'))
        continue
    points.append(dict(id=f'spf:portal:{index}',mapId=frame['id'],name=row['name'],category='Portal',
                       x=(frame['maxY']-p['y'])/(frame['maxY']-frame['minY']),y=(frame['maxX']-p['x'])/(frame['maxX']-frame['minX']),
                       source='Forever reference · transport landmarks',sourceUrl=portal_source,faction=faction,
                       notes='**Destination:** '+row['name'].removeprefix('Portal to ')+'.'))
    landing=row['to'].keyed;landing_frame=frame_for(landing)
    counterpart=next((other for other in portal_rows if other is not row and distance(other['from'].keyed,landing)<=24
                      and abs(other['from'].keyed['z']-landing['z'])<=10 and distance(other['to'].keyed,p)<=24),None)
    if landing_frame is None or counterpart is None:continue
    counterpart_index=next(i for i,table in enumerate(portals['ns.Portals'].array,1) if table.keyed is counterpart)
    # Keep the published landing coordinate, its older provenance and its measured
    # offset from the matching current threshold. Never substitute an invented landing.
    token=f'portal:fixed:{index}'
    for suffix,position,region,name in [('',p,frame,row['name']),(':landing',landing,landing_frame,row['name'].removeprefix('Portal to '))]:
        nodes.append(dict(id=f'spf:portal:{index}'+suffix,name=name,position={k:position[k] for k in ('map','x','y','z')},
                          accessToken=token if not suffix else '',classToken='',faction=faction,mode='Portal',sourceUrl=portal_source,mapId=region['id']))
    edges.append(dict(id=f'spf:portal-link:{index}',from_=f'spf:portal:{index}',to=f'spf:portal:{index}:landing',mode='Portal',seconds=5,
                      costCopper=0,faction=faction,requirements=[token],sourceUrl=portal_source,destinationPoiId=f'spf:portal:{counterpart_index}',
                      notes=f"Fixed public portal; upstream classic-db landing reference revalidated within {distance(counterpart['from'].keyed,landing):.1f} yards of the opposite current-build AreaTrigger. Arrival remains unobserved."))
    edges[-1]['from']=edges[-1].pop('from_')
# The two current outer tram thresholds define the existing free crossing without
# importing old interior landing coordinates or drawing an underground trajectory.
tram_gates=[row.keyed for row in portals['ns.Portals'].array if row.keyed['kind']=='passage'
            and row.keyed['from'].keyed['map'] in (0,1,2991) and row.keyed['to'].keyed['map']==369]
if len(tram_gates)==2:
    tram_nodes=[]
    for index,row in enumerate(tram_gates,1):
        p=row['from'].keyed;frame=frame_for(p)
        if frame is None:continue
        node=dict(id=f'spf:tram:{index}',name='Deeprun Tram · '+map_names.get(frame['id'],row['name']),
                  position={k:p[k] for k in ('map','x','y','z')},accessToken='',classToken='',faction='Alliance',mode='Tram',
                  sourceUrl=portal_source,mapId=frame['id'])
        nodes.append(node);tram_nodes.append(node)
    if len(tram_nodes)==2:
        tram_points=json.loads((root/'vendor/travel/map-points.json').read_text(encoding='utf-8'))['points']
        for a,b in (tram_nodes,tram_nodes[::-1]):
            target=next(p['id'] for p in tram_points if p['category']=='Tram' and p['mapId']==b['mapId'])
            edges.append(dict(id=a['id']+':crossing',from_=a['id'],to=b['id'],mode='Tram',seconds=200,costCopper=0,
                              faction='Alliance',requirements=[],sourceUrl=portal_source,destinationPoiId=target,
                              notes='Free public tram; crossing and loading allowance are estimates.'))
            edges[-1]['from']=edges[-1].pop('from_')
(out/'travel.json').write_text(json.dumps(dict(clientKey='Forever/1.60.1/71139',nodes=nodes,edges=edges,mapPoints=points,
                                             sources=review['sources'],unmappedTransportPoints=unmapped),separators=(',',':')))
p=out/'manifest.json';manifest=json.loads(p.read_text());manifest['frames']=frames
manifest['transportReviewSha256']=hashlib.sha256(review_path.read_bytes()).hexdigest()
manifest['excludedTransportRoutes']=review['excludedRoutes']
manifest['files']={name:hashlib.sha256((out/name).read_bytes()).hexdigest() for name in ['world-navigation.zip','frames.json','travel.json','LICENSE','THIRD_PARTY.md']}
manifest['outputSha256']=manifest['files']['world-navigation.zip'];p.write_text(json.dumps(manifest,indent=2)+'\n')
print(f'Prepared {len(frames)} map frames, {len(flight_nodes)} flight points, {len(docks)} public docks/towers, {len(points)} landmarks and {len(edges)} directed connections.')
