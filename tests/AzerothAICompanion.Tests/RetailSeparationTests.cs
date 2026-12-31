using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class RetailSeparationTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void RetailPublicChartsShowVerifiedReturnsWithoutGrantingNewRoutes()
    {
        var state=RetailTests.State();
        var atlas=RetailAtlas.For(state);
        var pins=atlas.World.SelectMany(m=>m.Points).ToLookup(p=>p.Id);
        var returns=atlas.Records().Where(r=>r.Dataset=="transport" && r.Id.EndsWith("/return")).ToArray();
        output.WriteLine($"Public returns={returns.Length}, maps={returns.Select(r=>r.MapId).Distinct().Count()}");
        Assert.Equal(40,returns.Length);
        Assert.Equal(32,returns.Select(r=>r.MapId).Distinct().Count());
        foreach (var row in returns)
        {
            var ids=row.Id.Split('/');
            var origin=Assert.Single(pins[ids[0]]);
            Assert.Equal(row.MapId,origin.MapId);
            Assert.Contains(atlas.TransfersFrom(origin),t=>t.Method==row.Category && t.To.Id==ids[1]);
        }
        var korthia=Assert.Single(pins["retail:KORTHIA"]);
        Assert.True(korthia.PortalDeparture);
        Assert.Contains(atlas.TransfersFrom(korthia),t=>t.To.Id=="retail:ORIBOS");
        Assert.DoesNotContain(RouteSources.Travel(state).Nodes,n=>n.MapPoiId==korthia.Id);
        var ashran=Assert.Single(pins["retail:STORMSHIELD_ASHRAN"]);
        Assert.DoesNotContain(atlas.TransfersFrom(ashran),t=>t.To.Id=="retail:PORTAL_STORMWIND_STORMSHIELD");
        Assert.DoesNotContain(returns,r=>r.Category is "taxi" or "phaseswitch" or "walk");
    }

    [Fact]
    public void RetailPortalProjectionPreservesSourceAndExcludesInteriorRouting()
    {
        var state=RetailTests.State();
        var atlas=RetailAtlas.For(state);
        var travel=RouteSources.Travel(state);
        var projected=atlas.World.SelectMany(m=>m.Points).Where(p=>p.Notes?.StartsWith("Projected from ")==true && p.PortalDeparture).ToArray();
        output.WriteLine($"Projected {projected.Length} departures {string.Join(",",projected.Select(p=>p.Id))}");
        var nodes=travel.Nodes.Where(n=>projected.Any(p=>p.Id==n.MapPoiId)).ToList();
        output.WriteLine($"Projected stations {string.Join(",",nodes.Select(n=>n.MapPoiId))}");
        foreach (var id in new[]{"STORMSHIELD_ASHRAN","WARSPEAR_ASHRAN"})
        {
            var pin=Assert.Single(projected,p=>p.Id=="retail:"+id);
            Assert.Equal(588,pin.MapId);
            var record=Assert.Single(atlas.Records(),r=>r.Dataset=="pois" && r.Id==id);
            Assert.Equal(4,record.Provenance.Sources!.Count);
            var data=Assert.IsType<System.Text.Json.Nodes.JsonObject>(record.Data);
            var alliance=id=="STORMSHIELD_ASHRAN";
            Assert.Equal(alliance?622:624,data["sourceMap"]!.GetValue<int>());
            Assert.Equal(pin.X,data["x"]!.GetValue<double>());
            var node=Assert.Single(nodes,n=>n.MapPoiId==pin.Id);
            Assert.Equal(1116,node.Position.Map);
            var links=travel.Edges.Where(e=>e.From==node.Id || e.To==node.Id).ToArray();
            Assert.Equal(alliance?4:2,links.Length);
            Assert.All(links,e=>{
                Assert.Equal(alliance?"Alliance":"Horde",e.Faction);
                Assert.Equal("Portal",e.Mode);
                Assert.NotEmpty(e.Requirements);
            });
        }
        var indoor=projected.Where(p=>p.Notes!.Contains("Interior reference only")).ToArray();
        Assert.Contains(indoor,p=>p.Id=="retail:ORIBOS");
        Assert.All(indoor,p=>Assert.DoesNotContain(nodes,n=>n.MapPoiId==p.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SearchSeparatesQuestIdentitiesAndChecksActualSites(bool retail)
    {
        var state=RetailTests.State(retail);
        var map=retail?37:1453;
        var pickup=new MapPoi("a",map,"Harbour","Quest",.2,.2,"Fixture",QuestId:901,QuestPhase:"Pickup");
        var other=pickup with {Id="b",QuestId=902};
        var second=pickup with {Id="c",X=.8,Y=.8};
        var objective=pickup with {Id="d",QuestId=null,QuestPhase="Objective"};
        var choices=Place.Locations([pickup,other,second,objective,objective with {Id="e",QuestStart=true}],state).ToList();
        Assert.Equal(4,choices.Count);
        var result=Assert.Single(choices,p=>p.Sources.Any(source=>source.QuestId==901));
        Assert.All(choices, p => Assert.DoesNotContain("#", p.Detail));
        Assert.Contains("Multiple locations", result.Detail);
        Assert.Contains(choices, p => p.Sources.Any(source => source.QuestId == 902) && p.Detail.Contains("20.0, 20.0"));
        var named = Assert.Single(Place.Locations([objective with { QuestId = 7 }], state));
        Assert.Contains("Example", named.Detail);
        Assert.Contains("Pick up",result.Detail);
        Assert.True(result.SeparateSites);
        Assert.False(result.Reached(map,new(.5,.5)));
        Assert.True(result.Reached(map,new(.8,.8)));
        Assert.True(result.Reached(map,new(.2,.2)));
        Assert.Contains(choices,p=>p.Detail.EndsWith("Objective"));
        var triangle=objective with {Geometry="Area",ShapePoints=[new(.1,.1),new(.4,.1),new(.1,.4)]};
        var circle=objective with {Id="f",Geometry="Area",X=.8,Y=.8,Radius=.1};
        var areas=Assert.Single(Place.Locations([triangle,circle],state));
        Assert.True(areas.Reached(map,new(.15,.15)));
        Assert.False(areas.Reached(map,new(.35,.35)));
        Assert.False(areas.Reached(map,new(.5,.5)));
        Assert.True(areas.Reached(map,new(.85,.85)));
        Assert.False(areas.Reached(map,new(.89,.89)));
        Assert.False(areas.Reached(map+1,new(.85,.85)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MapSearchRanksVerifiedDatesBeforeLimitingEquivalentNames(bool retail)
    {
        var state=RetailTests.State(retail);
        var key=SqliteKnowledgeStore.ClientKey(state)!;
        var map=retail?37:1453;
        var pin=new MapPoi("old",map,"Harbour","Landmark",.25,.25,"Source","https://example.com/old");
        ResearchKnowledge Source(string id,long at)=>new(key,at,2000,pin with
            {Id=id,SourceUrl="https://example.com/"+id},OwnerCharacterId:state.CharacterId);
        state=state with {
            Research=[Source("old",100),Source("future",1100),Source("expired",800) with {ExpiresAt=999},
                Source("foreign",900) with {ClientKey=SqliteKnowledgeStore.ClientKey(RetailTests.State(!retail))!}],
            ChatMapReferences=[Source("chat",500)],
            RequestedSteps=[new("visit","Visit","Visit",600,true,Source("request",600),null)]
        };
        var evidence=ResearchMapPins.SearchEvidence(state,1000).ToArray();
        Assert.Equal(new[]{"request","chat","old"},evidence.Select(e=>e.Location.Id));
        Assert.True(evidence[0].Location.NextStep);
        var dates=evidence.ToDictionary(e=>e.Location,e=>e.ResearchedAt);
        var result=Assert.Single(Place.Locations(evidence.Reverse().Select(e=>e.Location).Prepend(pin with {Id="undated"}),state,dates));
        Assert.Equal(new[]{"request","chat","old","undated"},result.Sources.Select(p=>p.Id));
        var others=Enumerable.Range(1,10).Select(i=>new Place("Harbour",10000+i,"Landmark"));
        var hits=Place.Find(others.Append(result).Append(new Place("Harbour road",1,"Map"){SourceObservedAt=999}),"Harbour");
        Assert.Equal(8,hits.Count);
        Assert.Equal(map,hits[0].MapId);
        Assert.Equal(10001,hits[1].MapId);
        Assert.False(state.RequestedSteps[0].Destination!.Location.NextStep);
        var snapshot=PlayerMapSnapshot.From(state with {
            MapObservation=new("available",300,new(){["mapId"]=(double)map,
                ["points"]=new System.Text.Json.Nodes.JsonArray(System.Text.Json.JsonSerializer.SerializeToNode(pin,Protocol.Json))}),
            Telemetry=new("available",900,new(){["mapId"]=(double)map,["x"]=.1,["y"]=.2})
        },1000);
        Assert.Single(snapshot.Points);
        Assert.Equal(900,snapshot.ObservedAt);
        Assert.Equal(300,snapshot.PointsObservedAt);
        Assert.Equal(300,(snapshot with {ObservedAt=999}).PointsObservedAt);
    }

    private static MemoryStream Without(Stream source,params string[] files)
    {
        using var input=source;
        var result = new MemoryStream();
        input.CopyTo(result);
        result.Position=0;
        using (var zip = new System.IO.Compression.ZipArchive(result,System.IO.Compression.ZipArchiveMode.Update,true))
        {
            var manifest = zip.GetEntry("manifest.json")!;
            System.Text.Json.Nodes.JsonArray rows;
            using(var stream=manifest.Open()) rows=System.Text.Json.Nodes.JsonNode.Parse(stream)!.AsArray();
            foreach (var file in files)
            {
                zip.GetEntry(file)!.Delete();
                rows.Remove(rows.Single(r=>r!["file"]!.ToString()==file));
            }
            manifest.Delete();
            using var output=zip.CreateEntry("manifest.json").Open();
            System.Text.Json.JsonSerializer.Serialize(output,rows);
        }
        result.Position=0;
        return result;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RestoreDoesNotMixDifferentBuildsOrDifferentMapInputs(bool newerBuild)
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            using var old=Without(GameFiles.Open("Retail.references.zip")!,"ContentTuning.csv","UiMapLink.csv");
            using (var zip=new System.IO.Compression.ZipArchive(old,System.IO.Compression.ZipArchiveMode.Update,true))
            {
                var manifest=zip.GetEntry("manifest.json")!;
                System.Text.Json.Nodes.JsonArray rows;
                using (var stream=manifest.Open()) rows=System.Text.Json.Nodes.JsonNode.Parse(stream)!.AsArray();
                if (newerBuild)
                {
                    foreach (var row in rows.Where(r=>r!["file"]!.ToString().EndsWith(".csv")))
                        row!["url"]=row["url"]!.ToString().Replace("12.1.7.71586","12.1.7.71587");
                }
                else
                {
                    var entry=zip.GetEntry("UiMap.csv")!;
                    using var bytes=new MemoryStream();
                    using (var read=entry.Open()) read.CopyTo(bytes);
                    bytes.WriteByte(10);
                    entry.Delete();
                    using (var write=zip.CreateEntry("UiMap.csv").Open()) write.Write(bytes.ToArray());
                    rows.Single(r=>r!["file"]!.ToString()=="UiMap.csv")!["sha256"]=
                        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes.ToArray()));
                }
                manifest.Delete();
                using var output=zip.CreateEntry("manifest.json").Open();
                System.Text.Json.JsonSerializer.Serialize(output,rows);
            }
            var directory=root.CreateSubdirectory("RetailReferences");
            File.WriteAllBytes(Path.Combine(directory.FullName,"current.zip"),old.ToArray());
            RetailAtlas.Restore(root.FullName);
            var active=RetailAtlas.For(RetailTests.State());
            Assert.Equal(newerBuild?"12.1.7.71587":"12.1.7.71586",active.Build);
            Assert.Empty(active.BaseLevels);
            Assert.NotEmpty(active.SkillLines);
            Assert.Null(active.MapSelections(946));
        }
        finally {root.Delete(true);RetailAtlas.Restore(root.FullName);}
    }

    [Fact]
    public async Task SameBuildRestoreKeepsDownloadedFishingAndAddsMissingReferenceTables()
    {
        var root=Directory.CreateTempSubdirectory();
        using var scope=PublicReferenceAssets.Isolate();
        try
        {
            var state=RetailTests.State();
            var package=RetailAtlas.For(state);
            var handler=new RetailTests.Revisions { Tag="\"first\"",
                Body="""{"updated":"2026-12-17","total":3,"zones":[{"zone":"Elwynn Forest","total":3,"spots":[{"spot":"Open water","total":3,"fish":[{"id":1,"name":"Fixture fish","count":3}]}]}]}""" };
            using var http=new HttpClient(handler);
            await package.RefreshAsync(http,root.FullName,new(null,null,true,""),default);
            var path=Path.Combine(root.FullName,"RetailReferences","current.zip");
            using var old=Without(File.OpenRead(path),"AreaTable.csv","UiMapArt.csv","UiMapArtStyleLayer.csv",
                "WorldMapOverlay.csv","SkillLine.csv","ContentTuning.csv","UiMapLink.csv");
            var original=old.ToArray();
            File.WriteAllBytes(path,original);
            RetailAtlas.Restore(root.FullName);
            var restored=RetailAtlas.For(state);
            Assert.Equal(3,FishingReferences.For(state)!.Total);
            Assert.Null(FishingReferences.For(RetailTests.State(false)));
            Assert.Equal(package.BaseLevels.Count,restored.BaseLevels.Count);
            Assert.Equal(package.SkillLines.Count,restored.SkillLines.Count);
            Assert.Equal(package.AreaViews.Count(),restored.AreaViews.Count());
            Assert.Equal(package.MapSelections(946)![947],restored.MapSelections(946)![947]);
            Assert.Equal(original,File.ReadAllBytes(path));
            Assert.False((await restored.CheckAsync(http,RetailAtlas.Client,default,manual:true)).Available);
            RetailAtlas.Restore(root.FullName);
            Assert.Equal(restored.Revision,RetailAtlas.For(state).Revision);
            handler.Body=handler.Body.Replace("2026-12-17","2026-12-18");
            await RetailAtlas.For(state).RefreshAsync(http,root.FullName,new(null,null,true,""),default);
            Assert.Equal(original,File.ReadAllBytes(path+".previous"));
            Assert.Equal(5,handler.Calls);
            RetailAtlas.Restore(root.FullName);
            Assert.Equal("2026-12-18",FishingReferences.For(state)!.PublishedDate);
            Assert.Equal(package.BaseLevels.Count,RetailAtlas.For(state).BaseLevels.Count);
        }
        finally {root.Delete(true);RetailAtlas.Restore(root.FullName);}
    }

    [Fact]
    public async Task EarlierArchivesRemainReadableButPartialAreaGroupsAreRejected()
    {
        using var incomplete=Without(GameFiles.Open("Retail.references.zip")!,"AreaTable.csv");
        Assert.Throws<InvalidDataException>(()=>new RetailAtlas(incomplete));
        using var old=Without(GameFiles.Open("Retail.references.zip")!,"AreaTable.csv","UiMapArt.csv","UiMapArtStyleLayer.csv","WorldMapOverlay.csv","SkillLine.csv","ContentTuning.csv");
        var previous=new RetailAtlas(old);
        Assert.Empty(previous.BaseLevels);
        Assert.Empty(previous.AreaViews);
        Assert.Empty(previous.SkillLines);
        using var http = new HttpClient(new RetailTests.Revisions());
        Assert.False((await previous.CheckAsync(http,RetailAtlas.Client,default)).Available);
        Assert.Equal(previous.Build,(await previous.CheckAsync(http,RetailAtlas.Client,default,manual:true)).Build);
        Assert.Equal(15,previous.World.SelectMany(m=>m.Points).Count(p=>p.Notes?.StartsWith("Projected from a single Retail zone frame.")==true));
        var current=RetailAtlas.For(RetailTests.State());
        var before=previous.World.SelectMany(m=>m.Points).Where(p=>p.Id.StartsWith("retail:area:")).ToList();
        var after=current.World.SelectMany(m=>m.Points).Where(p=>p.Id.StartsWith("retail:area:")).ToList();
        output.WriteLine($"Landmarks before={before.Count}, after={after.Count}, added maps={after.Select(p=>p.MapId).Except(before.Select(p=>p.MapId)).Count()}");
        Assert.True(after.Count>before.Count);
        var icons=after.Where(p=>p.Category=="Landmark" && p.Notes?.Contains("without an area ID")==true).ToArray();
        output.WriteLine($"Unassigned icons={icons.Length}, maps={icons.Select(p=>p.MapId).Distinct().Count()}, terrain={icons.Count(p=>p.Notes!.Contains("Mainline terrain"))}");
        Assert.Contains(icons,p=>p.Id=="retail:area:3025" && p.Notes!.Contains("unique zone frame"));
        Assert.Contains(icons,p=>p.Id=="retail:area:7916" && p.Notes!.Contains("Mainline terrain"));
        Assert.DoesNotContain(before,p=>p.Id=="retail:area:7916");
        Assert.DoesNotContain(before,p=>p.Notes?.Contains("Mainline terrain")==true);
        Assert.Equal(icons.Length,icons.DistinctBy(p=>p.Id).Count());
        Assert.DoesNotContain(after,p=>p.Id=="retail:area:8176");
        Assert.All(icons,p=>{
            Assert.Contains(p.MapId,current.WorldZones);
            Assert.Contains("AreaPOI",p.SourceUrl);
            Assert.Equal("Landmark",p.Category);
        });
    }

    [Fact]
    public void TerrainLookupUsesOnlyTheMatchingRetailArchive()
    {
        var state=RetailTests.State();
        var atlas=RetailAtlas.For(state);
        var rows=GameDataReferenceCatalog.Capture(state,"").ToList();
        Assert.Contains(rows,r=>r.Dataset=="mapHierarchy" && r.MapId==37);
        Assert.Contains(rows,r=>r.Dataset=="resources" && r.Id=="maps");
        Assert.Contains(rows,r=>r.Dataset=="assets" && r.Category=="Terrain");
        var frames=rows.Where(r=>r.Dataset=="terrain" && r.Category=="Transform").ToList();
        Assert.Contains(frames,r=>r.MapId==37);
        Assert.DoesNotContain(frames,r=>r.MapId==38);
        Assert.All(frames,r=>Assert.Equal(RetailAtlas.Client,r.Provenance.SourceClientKey));
        Assert.Empty(atlas.Coverage(RetailTests.State(false)));
        state.Sections["client"].Data!["build"]="71587";
        Assert.Empty(atlas.Coverage(state));
        state.Sections.Remove("client");
        Assert.Empty(atlas.Coverage(state));
    }

    [Fact]
    public void ZoneOwnershipRejectsAmbiguousCyclicAndForeignAssignments()
    {
        Dictionary<int,Dictionary<string,string>> areas = new()
        {
            [1]=new() { ["ContinentID"]="4", ["ParentAreaID"]="2" },
            [2]=new() { ["ContinentID"]="4", ["ParentAreaID"]="1" }
        };
        var known = new[]{37,37}.ToLookup(_=>2);
        Assert.Equal(37,RetailAtlas.ParentZone(1,4,areas,known));
        Assert.Null(RetailAtlas.ParentZone(1,0,areas,known));
        Assert.Null(RetailAtlas.ParentZone(1,4,areas,new[]{37,38}.ToLookup(_=>2)));
        Assert.Null(RetailAtlas.ParentZone(1,4,areas,Array.Empty<int>().ToLookup(_=>2)));
        Assert.Null(RetailAtlas.ParentZone(3,4,areas,known));
        var none=Array.Empty<int>().ToLookup(_=>2);
        Assert.Null(RetailAtlas.ParentZone(1,4,areas,none,0));
        Assert.Null(RetailAtlas.ParentZone(3,4,areas,none,0));
        Assert.Null(RetailAtlas.ParentZone(1,0,areas,none,0));
        Assert.Null(RetailAtlas.ParentZone(1,4,areas,new[]{37,38}.ToLookup(_=>2),0));
        areas[2]["ParentAreaID"]="0";
        Assert.Equal(0,RetailAtlas.ParentZone(1,4,areas,none,0));
        Assert.Null(RetailAtlas.ParentZone(1,4,areas,none));
    }

    [Fact]
    public void RegionSearchKeepsMissingBoundsOffTheMap()
    {
        Assert.Empty(RetailAtlas.SharedAreas([]));
        Assert.Empty(RetailAtlas.SharedAreas([[1,2],[],[1,2]]));
        Assert.Equal(2,Assert.Single(RetailAtlas.SharedAreas([[0,1,2,2],[0,2,3],[2,3]])));
        var atlas = RetailAtlas.For(RetailTests.State());
        var places = Place.Areas(atlas).ToList();
        var interiors=atlas.AreaViews.Where(v=>v.InteriorMap!=null).ToArray();
        output.WriteLine($"Interiors={interiors.Length}, zones={interiors.Select(v=>v.MapId).Distinct().Count()}, examples={string.Join(",",interiors.Take(6).Select(v=>v.Name))}");
        var mine=Assert.Single(interiors,v=>v.InteriorMap==426);
        Assert.Equal(37,mine.MapId);
        var match=Assert.Single(places,p=>p.MapId==37 && p.Name=="Echo Ridge Mine");
        Assert.Contains("interior map extent",match.Detail);
        Assert.Empty(match.Sources);
        Assert.NotNull(match.Center);
        Assert.Contains(atlas.Records(),r=>r.MapId==37 && r.Name==mine.Name &&
            System.Text.Json.JsonSerializer.Serialize(r.Data).Contains("Entrance, access and player floor unknown"));
        Assert.All(interiors,v=>{
            Assert.True(atlas.FlightArt.ContainsKey(v.InteriorMap!.Value));
            Assert.True(atlas.FlightArt.ContainsKey(v.MapId));
            Assert.NotNull(v.SearchBounds);
            Assert.Null(atlas.TerrainFocus(v));
        });
        var extra=atlas.SearchAreas.Except(atlas.AreaViews).ToList();
        output.WriteLine($"Terrain-only names={extra.Count}, maps={extra.Select(a=>a.MapId).Distinct().Count()}");
        Assert.Contains(extra,a=>a.MapId==2397 && a.Name=="Path of Predation");
        Assert.All(extra,a=>Assert.NotNull(atlas.TerrainFocus(a)));
        Assert.Equal(places.Count,places.DistinctBy(p=>(p.MapId,p.Name)).Count());
        Assert.DoesNotContain(extra,a=>a.MapId==2369);
        var zones = atlas.World.Where(m=>atlas.WorldZones.Contains(m.Id)).ToList();
        var covered = zones.Where(m=>m.Points.Count>0).Select(m=>m.Id).ToHashSet();
        var conditional=atlas.SearchAreas.Where(v=>v.Conditional).ToArray();
        output.WriteLine($"Conditional names={conditional.Length}, zones={conditional.Select(v=>v.MapId).Distinct().Count()}");
        Assert.Contains(conditional,v=>v.MapId==89 && v.Name=="Cenarion Enclave");
        var byName=places.ToDictionary(p=>(p.MapId,p.Name));
        Assert.All(conditional,v=>
        {
            var place=byName[(v.MapId,v.Name)];
            Assert.Null(place.Center);
            Assert.Empty(place.TerrainParts);
            Assert.Contains("conditional map, zone only",place.Detail);
            Assert.DoesNotContain($"map {v.MapId}", place.Detail);
        });
        var entrances=zones.SelectMany(z=>z.Points).Where(p=>p.JournalInstanceId!=null).ToArray();
        var state=RetailTests.State();
        var linked=entrances.Where(p=>InstanceGuideLinks.ForPoi(p,state).Count==1).ToArray();
        output.WriteLine($"Entrances={entrances.Length}, DB2={entrances.Count(p=>p.Source=="Retail AreaPOI")}, zones={entrances.Select(p=>p.MapId).Distinct().Count()}, linked={linked.Length}, instances={linked.Select(p=>InstanceGuideLinks.ForPoi(p,state)[0].Instance!.GameMapId).Distinct().Count()}");
        Assert.Equal(entrances.Length,entrances.DistinctBy(p=>p.Id).Count());
        Assert.DoesNotContain(entrances.GroupBy(p=>(p.MapId,p.JournalInstanceId)),g=>g.Select(p=>p.Source).Distinct().Count()>1);
        Assert.True(covered.Count>=154);
        Assert.Contains(linked,p=>p.Category=="Dungeon");
        Assert.Contains(linked,p=>p.Category=="Raid");
        Assert.All(linked,p=>Assert.Equal(p.Category,InstanceGuideLinks.ForPoi(p,state)[0].Instance!.Kind));
        var views = places.Select(p=>p.MapId).ToHashSet();
        Assert.True(views.Union(covered).Count()>=194);
        output.WriteLine($"Areas={places.Count}, focused={places.Count(p=>p.Center!=null)}, zones={zones.Count}, with pins={covered.Count}, with views={views.Count}, either={views.Union(covered).Count()}, landmarks={zones.Sum(m=>m.Points.Count(p=>p.Id.StartsWith("retail:area:")))}");
        Assert.Contains(places,p=>p.Center==null);
        Assert.Contains(places,p=>p.Center!=null);
        Assert.Contains(places,p=>atlas.PhasedBaseArt.ContainsKey(p.MapId));
        Assert.Contains(places,p=>p.MapId==1165 && p.Name=="Port of Zandalar" && p.Center==null);
        Assert.Contains(places,p=>p.MapId==376 && p.Name=="Sunsong Ranch" && p.Center==null);
        var orchard=Assert.Single(places,p=>p.MapId==37 && p.Name=="Mirror Lake Orchard");
        Assert.Contains("Mainline terrain",orchard.AreaSource);
        Assert.NotNull(orchard.Center);
        // Area 89 spans chunks [494,501) by [795,798) in world 0.
        Assert.Equal((1535.4200439453-14.5*100/3)/(1535.4200439453+1935.4200439453),orchard.Center.X,6);
        Assert.Equal((-7939.580078125+284.5*100/3)/(10254.200195312-7939.580078125),orchard.Center.Y,6);
        Assert.Equal((700d/3)/(1535.4200439453+1935.4200439453),orchard.Width,6);
        Assert.Equal(3,orchard.TerrainParts.Count);
        var emptyCorner=new MapPoint(orchard.Center.X+orchard.Width*.4,orchard.Center.Y-orchard.Height*.4);
        Assert.False(orchard.Reached(37,emptyCorner));
        Assert.True(orchard.Reached(37,orchard.Center));
        Assert.False(orchard.Reached(38,orchard.Center));
        var split=Assert.Single(Place.Find([orchard with {TerrainParts=[new(.1,.1,.1,.1),new(.8,.8,.1,.1)],
            Center=new(.5,.5),Width=.8,Height=.8}],orchard.Name));
        Assert.True(split.Reached(37,new(.15,.15)));
        Assert.True(split.Reached(37,new(.85,.85)));
        Assert.False(split.Reached(37,new(.5,.5)));
        var terrainPlaces=places.Where(p=>p.AreaSource?.Contains("Mainline terrain")==true).ToArray();
        output.WriteLine($"Terrain search extents={terrainPlaces.Length}, zones={terrainPlaces.Select(p=>p.MapId).Distinct().Count()}");
        Assert.NotEmpty(terrainPlaces);
        var view=Assert.Single(atlas.AreaViews,v=>v.MapId==37 && v.Name==orchard.Name);
        Assert.Null(view.SearchBounds);
        Assert.Null(atlas.TerrainFocus(view with {TerrainWorld=1}));
        Assert.Null(atlas.TerrainFocus(view with {TerrainArea=0}));
        Assert.Null(atlas.TerrainFocus(view with {SearchBounds=new(0,0,.2,.3)}));
        Assert.All(places,p=>{
            Assert.Contains(p.MapId,atlas.WorldZones);
            if (atlas.PhasedBaseArt.ContainsKey(p.MapId))
            {
                Assert.Null(p.Center);
                Assert.Contains("WorldMapOverlay",p.AreaSource);
            }
            Assert.Contains("12.1.7.71586",p.AreaSource);
            Assert.Empty(p.Sources);
            if (p.Center is {} c)
            {
                if (p.Detail.EndsWith("(terrain region)"))
                {
                    Assert.Contains("Mainline terrain",p.AreaSource);
                    Assert.NotEmpty(p.TerrainParts);
                    Assert.All(p.TerrainParts,part=>Assert.True(part.Valid && part.Apply(new(0,0)).Valid &&
                        part.Apply(new(1,1)).Valid));
                }
                else if (p.Detail.EndsWith("(interior map extent)"))
                    Assert.Contains("UiMapAssignment",p.AreaSource);
                else Assert.Contains("WorldMapOverlay",p.AreaSource);
                Assert.True(c.Valid);
                Assert.True(p.Width>0 && p.Height>0);
                Assert.InRange(c.X-p.Width/2,-1e-10,1);
                Assert.InRange(c.Y+p.Height/2,0,1.0000000001);
            }
        });
        Assert.DoesNotContain(atlas.Records().Where(r=>r.Id.StartsWith("overlay:")),
            r=>System.Text.Json.JsonSerializer.Serialize(r.Data).Contains("SearchBounds"));
    }

    [Fact]
    public void JournalSearchSeparatesInstanceNamesFromUnmappedEntriesAndPrivatePositions()
    {
        var state=RetailTests.State();
        var atlas=RetailAtlas.For(state);
        var unplaced=Place.Unplaced(atlas.Floors).ToList();
        var result=Assert.Single(unplaced,p=>p.Name=="Executioner Gore");
        Assert.Null(result.Center);
        Assert.Empty(result.Sources);
        Assert.Contains("floor unknown",result.Detail);
        Assert.Equal(48,atlas.Floors.Single(f=>f.Id==result.MapId).Instance!.GameMapId);
        Assert.True(result.InstanceOnly);
        Assert.DoesNotContain(unplaced,p=>p.Name=="Sha of Anger");
        var journal=Place.JournalEntries(atlas,state).ToList();
        var world=Assert.Single(journal,p=>p.Name=="Sha of Anger");
        Assert.Equal(0,world.MapId);
        Assert.Null(world.Center);
        Assert.Equal("Pandaria",world.Journal!.Journal);
        Assert.Empty(Place.JournalEntries(atlas,RetailTests.State(false)));
        state.Sections["client"].Data!["build"]="71587";
        Assert.Empty(Place.JournalEntries(atlas,state));
        var records=atlas.Records().Where(r=>r.Dataset=="bosses").ToList();
        var names=records.Where(r=>r.MapId==null).ToList();
        Assert.Equal(unplaced.Count+journal.Count,names.Count);
        Assert.All(names,r=>{
            var data=System.Text.Json.JsonSerializer.SerializeToNode(r.Data,Protocol.Json)!;
            Assert.False(data["positionAvailable"]!.GetValue<bool>());
            Assert.Null(data["bossKey"]);
            Assert.Null(data["x"]);
            Assert.Null(data["y"]);
            Assert.Equal(RetailAtlas.Client,r.Provenance.SourceClientKey);
        });
        Assert.Null(Assert.Single(names,r=>r.Id=="journal:691").Instance);
        Assert.Contains("retail-48",Assert.Single(names,r=>r.Id=="journal:1144").Instance);
        var positioned=records.Where(r=>r.MapId!=null).ToList();
        Assert.All(positioned,r=>Assert.Contains(r.MapId,atlas.Floors.Select(f=>(int?)f.Id)));
        var distinct=positioned.Select(r=>System.Text.Json.JsonSerializer.SerializeToNode(r.Data,Protocol.Json)!
            ["entry"]!["journalEncounterId"]!.GetValue<int>()).Distinct().Count();
        output.WriteLine($"Retail journal placed={distinct}, pins={positioned.Count}, instance only={unplaced.Count}, journal only={journal.Count}");
        Assert.Equal(1155,distinct+names.Count);
        var forever=InstanceMapCatalog.Maps;
        var examples=forever.Take(2).Select((m,i)=>m with { Instance=m.Instance! with
            { Slug="example",Floor=i+1,UnplacedBosses=["Example"] } }).ToList();
        Assert.Equal(examples[0].Id,Assert.Single(Place.Unplaced(examples.AsEnumerable().Reverse())).MapId);
        output.WriteLine($"Forever unplaced={Place.Unplaced(forever).Count()}, pins={forever.Sum(m=>m.Points.Count)}");
        foreach (var (edition,views) in new[]{("Forever",forever),("Retail",atlas.Floors)})
        {
            var pins=views.SelectMany(m=>m.Points.Where(p=>p.Category=="Boss")
                .Select(p=>(m.Instance!.Slug,p.Name))).ToHashSet();
            var all=pins.Union(views.SelectMany(m=>(m.Instance!.UnplacedBosses??[])
                .Select(name=>(m.Instance!.Slug,name)))).Count();
            output.WriteLine($"{edition} instance names placed={pins.Count}/{all}");
            Assert.InRange(pins.Count,1,all);
        }
    }

    [Fact]
    public void ContinentLandTakesPriorityOverSmallerOverlappingCharts()
    {
        var state=RetailTests.State();
        var atlas=RetailAtlas.For(state);
        var charts=new HashSet<int>();
        var corrected=new HashSet<int>();
        var mismatch=RetailTests.State();
        mismatch.Sections["client"].Data!["build"]="71587";
        using var canvas=new MapCanvas {Size=new(1002,668),RetailTargets=true};
        foreach (var id in atlas.FlightContinents)
        {
            canvas.MapTargets=RetailMapImage.Targets(atlas,id);
            var land=new MapNeighbors(id,state);
            var stale=new MapNeighbors(id,mismatch);
            foreach (var (target,part) in atlas.ContinentStrips(id))
            {
                charts.Add(target.MapId);
                if (corrected.Contains(target.MapId)) continue;
                var middle=part.Apply(new(.5,.5));
                var pixel=new System.Drawing.Point((int)Math.Round(middle.X*1002),(int)Math.Round(middle.Y*668));
                if (canvas.View.Unproject(pixel.X,pixel.Y,1002,668) is not {} p || !part.Contains(p)
                    || land.ContinentLand(p)?.MapId!=target.MapId) continue;
                canvas.Neighbors=null;
                if (canvas.HitTestLand(pixel) is not {} smaller || smaller.MapId==target.MapId) continue;
                canvas.Neighbors=land;
                Assert.Equal(target.MapId,canvas.HitTestLand(pixel)?.MapId);
                Assert.Null(stale.ContinentLand(p));
                corrected.Add(target.MapId);
            }
        }
        output.WriteLine($"Retail continent targets={charts.Count}, overlap corrections={corrected.Count}");
        Assert.True(corrected.Count>=64);
        Assert.Empty(atlas.ContinentStrips(37));
    }

    [Fact]
    public void NeighborBrowsingUsesOwnedLandWithinEachEdition()
    {
        var view=new MapViewport();
        var size=new System.Drawing.Size(1002,668);
        foreach (var retail in new[]{false,true})
        {
            var state=RetailTests.State(retail);
            var hierarchy=MapCatalog.Hierarchy(state);
            var zones=retail ? RetailAtlas.For(state).WorldZones
                : MapCatalog.WorldMaps.Where(m=>hierarchy.Find(m.Id)?.Kind is "Region" or "City").Select(m=>m.Id).ToHashSet();
            var hits=new HashSet<(int From,int To)>();
            var samples=new Dictionary<int,System.Drawing.Point>();
            foreach(var id in zones)
            {
                var neighbors=new MapNeighbors(id,state);
                for(int i=1;i<20;i++)
                foreach(var pixel in new System.Drawing.Point[]{new(1,668*i/20),new(1000,668*i/20),new(1002*i/20,1),new(1002*i/20,666)})
                {
                    if(neighbors.Hit(pixel,size,view,96) is not {} link) continue;
                    Assert.NotEqual(id,link.MapId);
                    Assert.Contains(link.MapId,zones);
                    Assert.Equal(hierarchy.Find(id)!.ParentMapId,link.ParentMapId);
                    if(retail) Assert.Contains(link.MapId,RetailAtlas.For(state).FlightArt.Keys);
                    hits.Add((id,link.MapId));
                    samples.TryAdd(id,pixel);
                }
            }
            output.WriteLine($"Neighbor edges Retail={retail}, zones={zones.Count}, origins={hits.Select(h=>h.From).Distinct().Count()}, links={hits.Count}");
            Assert.True(samples.Count>=(retail?132:43));
            if(!retail)continue;
            state.Sections["client"].Data!["build"]="71587";
            foreach(var (from,pixel) in samples)
                Assert.Null(new MapNeighbors(from,state).Hit(pixel,size,view,96));
        }
    }

    [Fact]
    public void ClippedNeighborStripsNeverSupplyCompleteSearchRegions()
    {
        var frame=new RetailRoads.Frame(1,0,[-100,-100,100,100,0,0,1,1])
            { Areas=new Dictionary<int,int[]> { [1]=[505,511,512,512,520,520,521,521], [2]=[0,0,1,1] } };
        Assert.Null(frame.AreaBounds(1));
        var part=Assert.Single(frame.AreaBounds(1,clipForBrowsing:true)!.Parts);
        Assert.Equal(0,part.Left);
        Assert.Equal(.5,part.Width,6);
        Assert.Null(frame.AreaBounds(1));
        Assert.Null(frame.AreaBounds(2,clipForBrowsing:true));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(200)]
    public void CompareNativeWalksOnEqualLengthZoneSamples(int yards)
    {
        foreach (var retail in new[]{false,true})
        {
            var state=RetailTests.State(retail);
            var terrain=RouteSources.Terrain(state);
            var zones=retail ? RetailAtlas.For(state).WorldZones.Order().ToArray()
                : MapCatalog.WorldMaps.Where(m=>MapCatalog.ReferenceHierarchy.Maps.Any(l=>l.MapId==m.Id &&
                    l.Kind is "Region" or "City")).Select(m=>m.Id).Order().ToArray();
            int framed=0,direct=0,partial=0,areaOnly=0,middleOnly=0,swimming=0,separated=0;
            foreach (var id in zones)
            {
                if (terrain.World(id,new(.5,.5)) is not {} middle) continue;
                var start=middle with { Y=middle.Y+yards/2d };
                var end=middle with { Y=middle.Y-yards/2d };
                bool InFrame(TerrainPoint p) => terrain.OnMap(p,id) is {} view && view.Map==id && view.Point.Valid;
                if (!InFrame(start) || !InFrame(end)) continue;
                framed++;
                var walk=terrain.Find(start,end,default);
                if (walk!=null) direct++;
                else
                {
                    walk=terrain.FindOriginApproach(start,end,default);
                    if (walk!=null)
                    {
                        partial++;
                        var first=walk.Points[0];
                        Assert.InRange(Math.Sqrt(Math.Pow(first.X-start.X,2)+Math.Pow(first.Y-start.Y,2)),0,80.001);
                    }
                    else
                    {
                        walk=terrain.FindQuestAreaApproach(start,end,default);
                        if (walk!=null) areaOnly++;
                        else
                        {
                            walk=terrain.BetweenAreas(start,end,default);
                            if (walk==null)
                            {
                                if (terrain.SeparatedWalk(start,end,default,allowNearby:true) is {} pieces)
                                {
                                    output.WriteLine($"Separated map={id}, yards={yards}, open={pieces.Before.NearbyStart}/{pieces.After.NearbyEnd}");
                                    separated++;
                                    Assert.True(pieces.Before.Points.Count>=6 && pieces.After.Points.Count>=6);
                                    static double Gap(TerrainPoint p,TerrainPoint q)=>
                                        Math.Sqrt(Math.Pow(p.X-q.X,2)+Math.Pow(p.Y-q.Y,2));
                                    var firstGap=Gap(start,pieces.Before.Points[0]);
                                    var lastGap=Gap(end,pieces.After.Points[^1]);
                                    var interior=Gap(pieces.Before.Points[^1],pieces.After.Points[0]);
                                    Assert.InRange(firstGap,0,IRouteTerrain.OriginApproachYards+.001);
                                    Assert.InRange(lastGap,0,IRouteTerrain.AreaApproachYards+.001);
                                    Assert.InRange(interior,1,12);
                                    if (pieces.Before.NearbyStart || pieces.After.NearbyEnd)
                                        Assert.InRange(firstGap+lastGap+interior,0,yards/2d+.001);
                                }
                                continue;
                            }
                            middleOnly++;
                            var first=walk.Points[0];
                            Assert.InRange(Math.Sqrt(Math.Pow(first.X-start.X,2)+Math.Pow(first.Y-start.Y,2)),0,80.001);
                        }
                        var last=walk.Points[^1];
                        Assert.InRange(Math.Sqrt(Math.Pow(last.X-end.X,2)+Math.Pow(last.Y-end.Y,2)),0,40.001);
                    }
                }
                if (walk.Swimming) swimming++;
                Assert.True(walk.Yards>0);
                Assert.All(walk.Points,p=>Assert.Equal(middle.Map,p.Map));
            }
            output.WriteLine($"Native sample Retail={retail}, yards={yards}, zones={zones.Length}, framed={framed}, direct={direct}, partial={partial}, areaOnly={areaOnly}, middleOnly={middleOnly}, swimming={swimming}, separated={separated}");
            Assert.True(direct>0);
            Assert.InRange(direct+partial+areaOnly+middleOnly,1,framed);
        }
    }

    [Fact]
    public void CompareReferenceCoverageWithinEachEdition()
    {
        foreach (var retail in new[] { false, true })
        {
            var state = RetailTests.State(retail);
            var atlas = retail ? RetailAtlas.For(state) : null;
            var flights = FlightReferences.For(state).Flights
                .Where(f => atlas == null || atlas.FlightMapNodes.Contains(f.Id)).ToList();
            var located = flights.Count(f => f.MapId != null && f.X != null && f.Y != null);
            var extra = flights.Count(f => f.MapId == null && atlas != null && atlas.FlightChart.TryGetValue(f.Id,out var pin)
                && atlas.Maps.Any(m => m.Id == pin.MapId));
            var maps = atlas?.World ?? MapCatalog.WorldMaps;
            if (atlas != null)
            {
                output.WriteLine($"Flight maps without coordinates={atlas.FlightMapOnly.Count}");
                var derived=maps.SelectMany(m=>m.Points).Where(p=>p.Notes?.StartsWith("Named by the published destination map.")==true)
                    .Select(p=>p.Id).ToHashSet();
                var travel=RouteSources.Travel(state);
                var stations=travel.Nodes.Where(n=>n.Mode=="Portal" && n.MapPoiId!=null && derived.Contains(n.MapPoiId))
                    .Select(n=>n.Id).ToHashSet();
                var directions=travel.Edges.Where(e=>stations.Contains(e.From) || stations.Contains(e.To)).ToArray();
                output.WriteLine($"Derived portal labels={derived.Count}, routed={stations.Count}, directions={directions.Length}, total portal directions={travel.Edges.Count(e=>e.Mode=="Portal")}");
                Assert.NotEmpty(stations);
                Assert.All(directions,e=>Assert.Equal("Portal",e.Mode));
                var landmarks = maps.SelectMany(m=>m.Points).Where(p=>p.Id.StartsWith("retail:area:")).ToList();
                Assert.True(landmarks.Count>=326);
                Assert.All(landmarks,p=>{
                    Assert.True(p.Valid);
                    Assert.Contains("AreaPOI",p.SourceUrl);
                    Assert.DoesNotContain(p.MapId,atlas.PhasedBaseArt.Keys);
                    Assert.False(p.NextStep);
                });
            }
            else
            {
                var zones = maps.Where(m=>MapCatalog.ReferenceHierarchy.Maps.Any(l=>l.MapId==m.Id && l.Kind is "Region" or "City")).ToArray();
                output.WriteLine($"Forever zones with points={zones.Count(m=>m.Points.Count>0)}/{zones.Length}");
            }
            var floors = atlas?.Floors ?? InstanceMapCatalog.Maps;
            var unique = floors.GroupBy(m => m.Instance!.GameMapId).Count(g => g.Count()==1);
            output.WriteLine($"Coverage retail={retail} flights={located}+{extra}/{flights.Count} worldWithPins={maps.Count(m=>m.Points.Count>0)}/{maps.Count} singleFloor={unique}/{floors.GroupBy(m=>m.Instance!.GameMapId).Count()}");
            Assert.InRange(located+extra,1,flights.Count);
            Assert.Equal(retail,extra > 0);
            Assert.True(unique > 0);
        }
    }

    [Fact]
    public void ImportedFishNeverAddToMeasuredSamples()
    {
        RetailMaterials.Entry[] entries = [
            new(1,"Test fish",37,"Example","Fishing","Pool",14,null,null),
            new(1,"Test fish",null,"Unmapped","Fishing","Stream",null,null,null),
            new(1,"Test fish",37,"Example","Fishing","Lake",null,null,26.5),
            new(2,"Test ore",37,"Example","Mining","Vein",3,null,null) { Line=2916,Minimum=1 }];
        var rows=FishingCatalogueForm.References(new("2026-12-01",10,
            [new("Example",37,"Lake",10,"OpenWater",[new(1,"Test fish",10)])]),entries);
        Assert.Equal(4,rows.Count);
        Assert.Equal("Unmapped",Assert.Single(rows,r=>r.MapId==null).Zone);
        Assert.Empty(RetailMaterials.Zones(entries.Where(e=>e.MapId==null),RetailTests.State()));
        Assert.Equal(10,rows.Sum(r=>r.Count));
        Assert.Equal(10,rows.Sum(r=>r.Total));
        Assert.Equal(26.5,Assert.Single(rows,r=>r.ReportedPercent.HasValue).ReportedPercent);
        Assert.All(rows.Where(r=>r.Source=="MatFinder"),r=>{
            Assert.Null(r.Total);
            Assert.Null(r.Count);
        });
        Assert.Empty(FishingCatalogueForm.References(null,[]));
    }

    [Fact]
    public void RetailZoneLevelsUseBaseIntervalsAndStayWithinBuild()
    {
        var state=RetailTests.State();
        var atlas=RetailAtlas.For(state);
        var levels=GameDataReferenceCatalog.Capture(state,"",atlas).Where(r=>r.Dataset=="zoneLevels").ToArray();
        Assert.Equal(192,levels.Length);
        Assert.Equal(145,levels.Count(r=>r.Provenance.Sources?.Count==2));
        Assert.Equal(47,levels.Count(r=>r.Provenance.Sources?.Count==4));
        Assert.All(levels,r=>{
            Assert.Contains(r.MapId!.Value,atlas.WorldZones);
            Assert.Equal(atlas.SourceClient,r.Provenance.SourceClientKey);
            Assert.Contains(r.Provenance.Sources!,s=>s.Url.Contains("/ContentTuning/"));
            Assert.Same(atlas.BaseLevels[r.MapId.Value],r.Data);
        });
        var tools=new GameDataToolSession(new GameDataSnapshot(levels,atlas.SourceClient,100));
        int Count(int level)
        {
            var result=tools.Invoke("game_data_query",new() {["dataset"]="zoneLevels",["mapId"]=1,["text"]=level.ToString()});
            return System.Text.Json.Nodes.JsonNode.Parse(result["contentItems"]![0]!["text"]!.ToString())!["total"]!.GetValue<int>();
        }
        Assert.Equal(1,Count(1));
        Assert.Equal(1,Count(30));
        Assert.Equal(0,Count(31));
        Assert.Contains("Base levels 1–30",MapSelectionArea.Tooltip(new(1,null,"Zone",null),true,atlas.BaseLevels));
        Assert.Contains("Base levels 30–35",MapSelectionArea.Tooltip(new(201,null,"Zone",null),true,atlas.BaseLevels));
        var other=new MapLink(1438,null,"Zone",null);
        Assert.Equal("Open Zone",MapSelectionArea.Tooltip(other,true));
        Assert.Contains("Suggested",MapSelectionArea.Tooltip(other));
        state.Sections["client"].Data!["build"]="71587";
        Assert.DoesNotContain(GameDataReferenceCatalog.Capture(state,"",atlas),r=>r.Dataset=="zoneLevels");
    }

    [Fact]
    public void RetailMaterialVendorsKeepNpcAndObjectIdentitiesSeparate()
    {
        var state=RetailTests.State();
        var atlas=RetailAtlas.For(state);
        var sale=new RetailMaterials.Entry(901,"Fixture ore",37,"Forest","Vendor","Trader",null,"Requires access",null)
            { VendorId=7,ReportedPoint=new(.2,.3),ReportedCost="10g" };
        var other=sale with {VendorId=8,ReportedPoint=new(.8,.3)};
        var node=sale with {Kind="Mining",VendorId=null,ObjectId=7};
        var vendors=RetailMaterials.Candidates([sale,other,node],atlas).ToList();
        Assert.Equal(2,vendors.Count);
        Assert.All(vendors,p=>Assert.Equal("Vendor",p.Category));
        Assert.Empty(RetailMaterials.Candidates([sale,sale with {ReportedPoint=null}],atlas));
        Assert.Empty(RetailMaterials.Candidates([sale,sale with {MapId=1}],atlas));
        var entries=new[]{sale,other,node};
        var places=Place.Locations(vendors,state);
        var offer=Assert.Single(RetailMaterials.Zones(entries,state,places));
        Assert.Equal(sale.Item,offer.Name);
        Assert.True(offer.SeparateSites);
        Assert.False(offer.Reached(37,new(.5,.3)));
        Assert.True(offer.Reached(37,new(.8,.3)));
        Assert.Single(RetailMaterials.Zones([sale],state,places).Single().Sources);
        Assert.All(RetailMaterials.Zones([sale with {ReportedPoint=null}],state,places),p=>Assert.Null(p.Center));
        Assert.Empty(RetailMaterials.Zones(entries,RetailTests.State(false),places));
        state.Sections["client"].Data!["build"]="71587";
        Assert.Empty(RetailMaterials.Zones(entries,state,places));
    }

    [Fact]
    public void MaterialSearchUsesZonesWithoutInventingNodes()
    {
        var state = RetailTests.State();
        RetailMaterials.Entry[] entries = [
            new(1,"Test fish",37,"Example","Fishing","Pool",null,null,null),
            new(1,"Test fish",37,"Example","Fishing","Lake",null,null,null),
            new(2,"Test ore",37,"Example","Mining","Vein",3,null,null) { Line=2916,Minimum=1 }];
        var fish = Assert.Single(RetailMaterials.Zones(entries,state));
        Assert.Null(fish.Center);
        Assert.Equal("Test fish",fish.Name);
        Assert.Empty(RetailMaterials.Zones(entries,RetailTests.State(false)));
        state.Sections["professions"] = new("available",101,new()
        {
            ["observedSkillLines"] = System.Text.Json.Nodes.JsonNode.Parse("""[{"skillId":186,"rank":1}]""")
        });
        Assert.Single(RetailMaterials.Zones(entries,state));
        state.Sections["professionSpecializations"]=new("partial",102,new()
        {
            ["professions"]=System.Text.Json.Nodes.JsonNode.Parse("""[{"professionID":2916,"parentProfessionID":186,"skillLevel":1}]""")
        });
        var ore = Assert.Single(Place.Find(RetailMaterials.Zones(entries,state),"Test ore"));
        Assert.Equal(37,ore.MapId);
        Assert.Null(ore.Center);
        var vein=Assert.Single(Place.Find(RetailMaterials.Zones(entries,state),"Vein"));
        Assert.Null(vein.Center);
        Assert.Empty(vein.Sources);
        Assert.Equal(ore.MapId,vein.MapId);
        var pin=new MapPoi("gather:37:1",37,"Vein","Mining",.2,.3,"GatherMate2",RetailMaterials.DataUrl,
            RequiredSkillId:2916,GatheringRequiredSkill:1,GatheringNoSkillUpAt:40);
        var sites=Place.Locations([pin],state);
        Assert.Empty(sites);
        state.Sections["professionSpecializations"].Data!["professions"]![0]!["maxSkillLevel"]=100;
        var linked=Assert.Single(Place.Find(RetailMaterials.Zones(entries,state,sites),"Test ore"));
        Assert.Equal(new MapPoint(.2,.3),linked.Center);
        Assert.Equal(pin,Assert.Single(linked.Sources));
        Assert.Equal(RetailMaterials.Source,linked.AreaSource);
        var mixed=Place.Locations([pin with {Id="other",X=.9,SourceUrl="https://example.com/vein"},
            pin with {Id="matfinder:node:999999",X=.7,SourceUrl=RetailMaterials.Source},pin],state);
        var filtered=Assert.Single(Place.Find(RetailMaterials.Zones(entries,state,mixed),"Test ore"));
        Assert.Equal(pin,Assert.Single(filtered.Sources));
        Assert.Equal(linked.Center,filtered.Center);
        Assert.False(filtered.Reached(37,new(.7,.3)));
        var cluster=Place.Locations([pin,pin with {Id="gather:37:2",X=.8}],state);
        var combined=Assert.Single(Place.Find(RetailMaterials.Zones(entries,state,cluster),"Test ore"));
        Assert.True(combined.SeparateSites);
        Assert.False(combined.Reached(37,new(.5,.3)));
        Assert.True(combined.Reached(37,new(.8,.3)));
        Assert.False(combined.Reached(1,new(.8,.3)));
        Assert.All(RetailMaterials.Zones([entries[2] with {MapId=1}],state,sites),p=>Assert.Null(p.Center));
        Assert.Empty(RetailMaterials.Zones(entries,RetailTests.State(false),[linked]));
        state.Sections["client"].Data!["build"]="71587";
        Assert.Empty(RetailMaterials.Zones(entries,state,[linked]));
    }

    [Fact]
    public void MailHintRequiresCurrentTerrainAndMatchingCharacter()
    {
        var state = ResearchFixture.Ground(RetailTests.State() with
        {
            Preferences = new() { BankAlt = new(true,"Quartermaster") },
            Advice = new(NextSteps:"1. Mail surplus.", Inventory:"At the mailbox: Mail cloth to Quartermaster."),
            AdviceMapPins = [new("mail",37,"Mailbox","Mailbox",.5,.5,"Fixture",NextStep:true)]
        },9990);
        var position = new VisualLocationPacket(VisualLocationPacket.HashCharacter(state.CharacterId),37,.5,.5,null,10000,1);
        Assert.Contains("Mail cloth",BankAdvice.Nearby(state,position,10000));
        Assert.Contains("Mail cloth",BankAdvice.Nearby(state with { NavigationOptions = new() { Enabled=false } },position,10000));
        Assert.Empty(BankAdvice.Nearby(state,position with { X=.6 },10000));
        Assert.Empty(BankAdvice.Nearby(RetailTests.State(false),position,10000));
        state.Sections["client"].Data!["build"]="71587";
        Assert.Empty(BankAdvice.Nearby(state,position,10000));
    }

    [Fact]
    public void InstanceIdentityAloneRequiresUniqueCompatibleFloor()
    {
        var state = RetailTests.State();
        var groups = RetailAtlas.For(state).Floors.GroupBy(m=>m.Instance!.GameMapId).ToList();
        var single = groups.First(g=>g.Count()==1).Single();
        var snapshot = new PlayerMapSnapshot(null,null,null,null,100,[],"");
        void Observe(MapDefinition map) => state.Sections["progression"] = new("available",101,new()
        {
            ["currentInstance"] = new System.Text.Json.Nodes.JsonObject
            {
                ["kind"] = map.Instance!.Kind == "Raid" ? "raid" : "party",
                ["instanceId"] = map.Instance.GameMapId
            }
        });
        Observe(single);
        Assert.Equal(single.Id,InstanceMapCatalog.PlayerMap(state,null,snapshot)?.Id);
        Assert.Null(InstanceMapCatalog.PlayerMap(state,null,snapshot with { MapId=37, ObservedAt=102 }));
        var multiple = groups.First(g=>g.Count()>1).First();
        Observe(multiple);
        Assert.Null(InstanceMapCatalog.PlayerMap(state,multiple,snapshot));
        Assert.Equal(multiple.Id,InstanceMapCatalog.PlayerMap(state,null,snapshot with { MapId=multiple.Instance!.UiMapId })?.Id);
        state.Sections["client"].Data!["build"]="71587";
        Assert.Null(InstanceMapCatalog.PlayerMap(state,null,snapshot with { MapId=multiple.Instance.UiMapId }));
    }

    [Fact]
    public void RouteLabelsReuseRetailStationPins()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var pins = atlas.World.SelectMany(m=>m.Points).ToLookup(p=>p.Id);
        var station = atlas.RoutingData.Nodes.First(n=>n.MapPoiId != null && pins.Contains(n.MapPoiId));
        var pin = pins[station.MapPoiId!].First();
        var anchor = new NavigationNode(station.Id,station.Name,pin.MapId,pin.X,pin.Y,station.SourceUrl);
        var notice = new TransportNotice("Travel",[],[new("Travel",anchor,Mode:station.Mode)]);
        Assert.Equal(pin.Id,Assert.Single(TransportMapNotes.OnMap(notice,state,atlas.Hierarchy,pin.MapId)).PoiId);
        var terrain = RouteSources.Terrain(state);
        var zone = terrain.World(37,new(.5,.5))!;
        var outer = terrain.OnMap(zone,13)!.Value;
        var projected = anchor with { MapId=13, X=outer.Point.X, Y=outer.Point.Y, OriginMapId=37 };
        var transfer = new TransportNotice("Travel",[],[new("Travel",projected)]);
        var position = Assert.Single(TransportMapNotes.OnMap(transfer,state,new([]),37)).Position;
        Assert.NotNull(position);
        Assert.Equal(.5,position.X,6);
        Assert.Equal(.5,position.Y,6);
        Assert.Null(Assert.Single(TransportMapNotes.OnMap(transfer,state,new([]),84)).Position);
    }

    [Theory]
    [InlineData("https://www.wowhead.com/forever-ptr/guide/flight-points-zeppelins-and-ships")]
    [InlineData("https://wowhead.com/de/forever-beta/npc=352")]
    public void TestRealmsCannotSupplyLiveDestinations(string url)
    {
        Assert.True(GameProduct.ConflictingSource(new(url),true));
        Assert.True(GameProduct.ConflictingSource(new(url),false));
    }
    [Fact]
    public void TerrainIsExactBuildAndNeverBridgesMissingRoads()
    {
        var state = RetailTests.State();
        var roads = Assert.IsType<RetailRoads>(RetailRoads.For(state,37));
        Assert.Null(RetailRoads.For(RetailTests.State(false),37));
        Assert.NotNull(RetailRoads.For(state,84));
        Assert.Null(RetailRoads.For(state,38));
        Assert.Null(RetailRoads.For(state,946));
        state.Sections["client"].Data!["build"]="71587";
        Assert.Null(RetailRoads.For(state,37));
        var region = Assert.Single(roads.Regions);
        RetailRoads.Cell At(int x,int y) => region.At(x,y);
        // The original height sample is a test fixture only.
        var vendor = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "game-fixtures.txt")).Trim();
        using var pilot = File.OpenRead(Path.Combine(vendor, "retail", "roads-37.json"));
        using var json = System.Text.Json.JsonDocument.Parse(pilot);
        var heights = json.RootElement.GetProperty("cells").EnumerateArray()
            .ToDictionary(c => (c[0].GetInt32(),c[1].GetInt32()),c => c[2].GetInt32());
        int checkedHeights=0;
        foreach (var ((x,y),cm) in heights)
        {
            if ((region.Data.Value.Flags(x,y)&1)==0) continue;
            var band=region.Data.Value.Height(x,y);
            Assert.NotNull(band);
            Assert.InRange(Math.Abs(band.Value-cm/100d),0,RetailRoads.Grid.HeightUncertainty);
            checkedHeights++;
        }
        Assert.True(checkedHeights>=1847);
        var start = At(4321,6399);
        var path = roads.Route(start,At(4032,6298));
        Assert.True(path.Count >= 290);
        Assert.All(path.Zip(path.Skip(1)), pair =>
        {
            Assert.InRange(Math.Abs(pair.First.X-pair.Second.X),0,1);
            Assert.InRange(Math.Abs(pair.First.Y-pair.Second.Y),0,1);
            var a = pair.First;
            var b = pair.Second;
            Assert.Equal(1,Math.Abs(a.X-b.X)+Math.Abs(a.Y-b.Y));
            Assert.True(a.Painted && b.Painted);
            int flags = region.Data.Value.Flags(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y));
            Assert.NotEqual(0,flags & (a.Y == b.Y ? 4 : 8));
            if (heights.TryGetValue((a.X,a.Y),out int first) && heights.TryGetValue((b.X,b.Y),out int second))
                Assert.InRange(Math.Abs(first-second),0,250);
        });
        Assert.True(path.Count(c => heights.ContainsKey((c.X,c.Y))) >= 290);
        Assert.Empty(roads.Route(start,At(4480,6410)));
        Assert.Null(roads.Nearest(new(0,0)));
    }

    // Check both components independently from the production A* search.
    // Finding no path within the audit limit is inconclusive unless one
    // frontier empties. A clipped component proves isolation only in-frame.
    private static string AuditComponents(RetailRoads.Frame frame,RetailRoads.Cell start,RetailRoads.Cell end)
    {
        int a=start.Y*8192+start.X,b=end.Y*8192+end.X;
        if (a==b) return "shared cell";
        var left=new HashSet<int>{a};
        var right=new HashSet<int>{b};
        var outgoing=new Queue<int>(left);
        var incoming=new Queue<int>(right);
        Span<int> neighbours=stackalloc int[4];
        while (left.Count+right.Count<RetailRoads.SearchLimit)
        {
            if (outgoing.Count==0 || incoming.Count==0) return "disconnected";
            var forward=left.Count<=right.Count;
            var queue=forward ? outgoing : incoming;
            var seen=forward ? left : right;
            var opposite=forward ? right : left;
            int key=queue.Dequeue();
            int count=frame.Neighbours(key%8192,key/8192,neighbours,1);
            for (int i=0;i<count;i++)
            {
                if (opposite.Contains(neighbours[i])) return "connected";
                if (seen.Add(neighbours[i])) queue.Enqueue(neighbours[i]);
            }
        }
        return "undetermined";
    }

    [Theory]
    [InlineData(70)]
    [InlineData(100)]
    [InlineData(200)]
    public void CompareWalksToFlightPointsWithPublishedPositions(int yards)
    {
        foreach (var retail in new[]{false,true})
        {
            var state=RetailTests.State(retail);
            var terrain=RouteSources.Terrain(state);
            var flights=RouteSources.Travel(state).Nodes.Where(n=>n.Mode=="Flight")
                .DistinctBy(n=>n.Position).ToArray();
            int framed=0,direct=0,partial=0,isolated=0,stationOnly=0,middle=0;
            var openStarts=new List<(double Missing,double Drawn)>();
            var failures=new Dictionary<string,int>();
            var split=0;
            long expanded=0;
            int exhausted=0;
            foreach (var flight in flights)
            {
                var end=flight.Position;
                var start=end with {Y=end.Y+yards,Z=null};
                if (terrain.OnMap(end) is not {} view || terrain.OnMap(start,view.Map)==null) continue;
                framed++;
                if (retail && RetailRoads.For(state,view.Map)?.Nearest(view.Point,true) is {} cell &&
                    cell.Region.Nearest(view.Point,true,end.Z) is {} target && !target.Region.Linked(target.X,target.Y))
                    isolated++;
                var path=terrain.Find(start,end,default);
                if (path!=null) direct++;
                else
                {
                    path=terrain.FindOriginApproach(start,end,default);
                    if (path!=null)
                    {
                        partial++;
                        var first=path.Points[0];
                        var missing=Math.Sqrt(Math.Pow(first.X-start.X,2)+Math.Pow(first.Y-start.Y,2));
                        Assert.InRange(missing,0,IRouteTerrain.OriginApproachYards+.001);
                        var drawn=path.Points.Zip(path.Points.Skip(1),(a,b)=>
                            Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2))).Sum();
                        openStarts.Add((missing,drawn));
                    }
                    else
                    {
                        path=terrain.FindFlightApproach(start,end,default);
                        if (path==null)
                        {
                            if (retail && terrain.OnMap(start,view.Map) is {} source &&
                                RetailRoads.Catalogue[view.Map].Regions.FirstOrDefault(f=>
                                    RetailTerrain.Project(f,end)==view.Point && RetailTerrain.Project(f,start)==source.Point) is {} frame)
                            {
                                var high=frame.Nearest(view.Point,true,end.Z);
                                var low=frame.Nearest(source.Point,true);
                                string reason=high==null ? "missing station surface" : !frame.Linked(high.X,high.Y) ?
                                    "isolated station" : low==null ? "missing start" : !frame.Linked(low.X,low.Y) ?
                                    "isolated start" : AuditComponents(frame,low,high);
                                if (reason=="disconnected")
                                {
                                    var budget=RetailRoads.SearchLimit;
                                    Assert.Empty(RetailRoads.Catalogue[view.Map].RouteBetween([low!],[high!],true,default,ref budget));
                                    expanded+=RetailRoads.SearchLimit-budget;
                                    if (budget==0) exhausted++;
                                }
                                if (IRouteTerrain.PartialApproachRange(yards*yards) &&
                                    terrain.SeparatedWalk(start,end,default,allowNearby:true) is {} pieces)
                                {
                                    split++;
                                    var left=pieces.Before.Points[^1];
                                    var right=pieces.After.Points[0];
                                    Assert.InRange(Math.Sqrt(Math.Pow(left.X-right.X,2)+Math.Pow(left.Y-right.Y,2)),1,12);
                                    Assert.False(pieces.After.NearbyEnd);
                                    Assert.True(IRouteTerrain.MatchesHeight(terrain.SurfaceHeight(pieces.After.Points[^1])!.Value,
                                        end.Z!.Value,terrain.SurfaceUncertainty));
                                    output.WriteLine($"Split flight {flight.Id}, nearby={pieces.Before.NearbyStart}");
                                }
                                failures[reason]=failures.GetValueOrDefault(reason)+1;
                            }
                            else if (retail)
                            {
                                var map=RetailRoads.Catalogue[view.Map];
                                // On an inset, raw projection onto the background may
                                // exist but reverse to a different world position.
                                var at=terrain.OnMap(start,view.Map)!.Value.Point;
                                var sourceFrame=map.Regions.First(f=>RetailTerrain.Project(f,start)==at);
                                var targetFrame=map.Regions.First(f=>RetailTerrain.Project(f,end)==view.Point);
                                Assert.NotSame(sourceFrame,targetFrame);
                                Assert.Equal(sourceFrame.World,targetFrame.World);
                                const string reason="separate frames";
                                failures[reason]=failures.GetValueOrDefault(reason)+1;
                                output.WriteLine($"Separate frames for {flight.Id}, map={view.Map}, world={end.Map}");
                            }
                            continue;
                        }
                        if (yards<=80)
                        {
                            Assert.False(path.NearbyStart);
                            double Gap(TerrainPoint p)=>Math.Sqrt(Math.Pow(p.X-end.X,2)+Math.Pow(p.Y-end.Y,2));
                            Assert.True(Math.Min(yards,Gap(path.Points[0]))-Gap(path.Points[^1])>=19.999);
                        }
                        if (path.NearbyStart)
                        {
                            middle++;
                            var first=path.Points[0];
                            var initial=Math.Sqrt(Math.Pow(first.X-start.X,2)+Math.Pow(first.Y-start.Y,2));
                            var final=Math.Sqrt(Math.Pow(path.Points[^1].X-end.X,2)+Math.Pow(path.Points[^1].Y-end.Y,2));
                            Assert.InRange(initial,0,IRouteTerrain.OriginApproachYards+.001);
                            Assert.InRange(initial+final,0,yards-20+.001);
                            if (yards==100 && initial>40.001)
                                output.WriteLine($"Redistributed flight approach {flight.Id} initial={initial:F1} final={final:F1}");
                            Assert.NotNull(terrain.SurfaceHeight(first));
                            Assert.True(path.Yards>=19.999);
                        }
                        else stationOnly++;
                        var last=path.Points[^1];
                        Assert.InRange(Math.Sqrt(Math.Pow(last.X-end.X,2)+Math.Pow(last.Y-end.Y,2)),0,40.001);
                        Assert.NotNull(terrain.SurfaceHeight(last));
                    }
                }
                Assert.Equal(end.Map,path.Points[^1].Map);
                if (end.Z is {} elevation && terrain.SurfaceHeight(path.Points[^1]) is {} surface)
                    Assert.True(IRouteTerrain.MatchesHeight(surface,elevation,terrain.SurfaceUncertainty));
            }
            if (retail)
            {
                output.WriteLine($"First projection failures {yards} "+string.Join(", ",failures));
                output.WriteLine($"Disconnected flight probes {yards}: split={split}, discoveries={expanded}, exhausted={exhausted}");
                Assert.Equal(framed-direct-partial-stationOnly-middle,failures.Values.Sum());
                Assert.Equal(0,exhausted);
                Assert.InRange(expanded,1,RetailRoads.SearchLimit);
                var (minDirect,minConnected)=yards switch
                {
                    70 => (378,670),
                    100 => (330,611),
                    200 => (294,472),
                    _ => throw new ArgumentOutOfRangeException(nameof(yards))
                };
                Assert.True(direct>=minDirect);
                Assert.True(direct+partial+stationOnly+middle>=minConnected);
                if (yards==200) Assert.True(direct+partial+stationOnly+middle+split>=484);
            }
            if (openStarts.Count>0)
                output.WriteLine(FormattableString.Invariant($"Flight partial Retail={retail}, yards={yards}, mean gap={openStarts.Average(p=>p.Missing):F1}, median length={openStarts.Select(p=>p.Drawn).Order().ElementAt(openStarts.Count/2):F1}, shorter than 20={openStarts.Count(p=>p.Drawn<20)}, under half shown={openStarts.Count(p=>p.Drawn<p.Missing)}"));
            output.WriteLine($"Flight walk Retail={retail}, yards={yards}, positions={flights.Length}, framed={framed}, direct={direct}, partial={partial}, isolated={isolated}, stationOnly={stationOnly}, middle={middle}");
            Assert.InRange(direct,1,framed);
            Assert.InRange(direct+partial,direct,flights.Length);
        }
    }

    [Fact]
    public void RetailTaxiHeightAuditKeepsUnsupportedSurfacesOutOfWalkingRoutes()
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        int measured=0,flat=0,compatible=0,shifted=0;
        foreach (var node in RouteSources.Travel(state).Nodes.Where(n=>n.Mode=="Flight"))
        {
            if (node.Position.Z is not {} z || terrain.OnMap(node.Position) is not {} view) continue;
            measured++;
            var map=RetailRoads.For(state,view.Map)!;
            if (map.Nearest(view.Point,true) is not {} horizontal) continue;
            flat++;
            var frame=horizontal.Region;
            var candidate=frame.Nearest(view.Point,true,z);
            if (candidate is null)
            {
                Assert.False(IRouteTerrain.MatchesHeight(frame.Data.Value.Height(horizontal.X,horizontal.Y)!.Value,
                    z,RetailRoads.Grid.HeightUncertainty));
                continue;
            }
            compatible++;
            if (horizontal!=candidate) shifted++;
            var h=frame.Data.Value.Height(candidate.X,candidate.Y)!.Value;
            Assert.InRange(Math.Abs(z-h)+RetailRoads.Grid.HeightUncertainty,0,10);
        }
        output.WriteLine($"Retail taxi elevations measured={measured}, horizontal={flat}, compatible={compatible}, shifted={shifted}");
        Assert.InRange(compatible,1,flat-1);
        Assert.True(shifted>0);
    }

    [Fact]
    public void StandaloneZonesUseTheirOwnWorldAndNeverInheritParentTerrain()
    {
        var state=RetailTests.State();
        var terrain=RouteSources.Terrain(state);
        foreach (var (map,world) in new[]{(1032,1898),(1033,1892),(2351,2736),(2352,2735),(2257,2695)})
        {
            var frame=Assert.Single(RetailRoads.For(state,map)!.Regions);
            Assert.Equal(world,frame.World);
            var cell=Linked(frame);
            var a=terrain.World(map,cell.Position)!;
            var b=terrain.World(map,frame.At(cell.X+1,cell.Y).Position)!;
            Assert.Equal(world,a.Map);
            Assert.Equal(2,terrain.Find(a,b,default)!.Points.Count);
            Assert.Null(terrain.Find(a,b with {Map=0},default));
            Assert.Null(terrain.OnMap(a,37));
            Assert.Null(RetailRoads.For(RetailTests.State(false),map));
        }
        // A structure-specific placement, two parent-dependent worlds and an absent Map record.
        foreach (var id in new[]{998,1577,2165,2598})
        {
            Assert.Null(RetailRoads.For(state,id));
            Assert.Null(terrain.World(id,new(.5,.5)));
        }
    }

    [Fact]
    public void EveryCoveredWorldAndZoneMapHasAnActualPathOnItsOwnGrid()
    {
        var state = RetailTests.State();
        var worlds = new HashSet<int>();
        var covered = new HashSet<int>();
        var hundredYards = new HashSet<int>();
        foreach (var map in RetailAtlas.For(state).World)
        {
            if (RetailRoads.For(state,map.Id) is not { } roads) continue;
            foreach (var region in roads.Regions)
            {
                var cell = Linked(region);
                var next = region.At(cell.X+1,cell.Y);
                Assert.True(cell.Position.Valid && next.Position.Valid);
                Assert.Equal(new[] { cell,next },roads.Route(cell,next,true));
                Assert.Equal(new[] { next,cell },roads.Route(next,cell,true));
                if (!hundredYards.Contains(map.Id) && StraightSegment(region) is { } segment)
                {
                    var path = roads.Route(segment.From,segment.To,true);
                    Assert.True(path.Count >= 25);
                    Assert.Equal(segment.From,path[0]);
                    Assert.Equal(segment.To,path[^1]);
                    hundredYards.Add(map.Id);
                }
                worlds.Add(region.World);
                covered.Add(map.Id);
            }
        }
        Assert.Equal(70,worlds.Count);
        Assert.Equal(238,covered.Count);
        Assert.Equal(224,covered.Count(RetailAtlas.For(state).WorldZones.Contains));
        output.WriteLine($"Straight 100-yard terrain samples={hundredYards.Count}");
        Assert.True(hundredYards.Count >= 206);
    }

    // Exercise at least 100 yards when the terrain has a straight run of 24 edges.
    private static (RetailRoads.Cell From,RetailRoads.Cell To)? StraightSegment(RetailRoads.Frame region)
    {
        var grid = region.Data.Value;
        foreach (var (tx,ty) in grid.Tiles())
        for (int y = Math.Max(ty,region.Top); y <= Math.Min(ty+127,region.Bottom); y++)
        for (int x = Math.Max(tx,region.Left); x <= Math.Min(tx+127,region.Right); x++)
        {
            if (x+24 <= region.Right)
            {
                int i = 0;
                while (i < 24 && (grid.Flags(x+i,y)&4) != 0) i++;
                if (i == 24) return (region.At(x,y),region.At(x+24,y));
            }
            if (y+24 <= region.Bottom)
            {
                int i = 0;
                while (i < 24 && (grid.Flags(x,y+i)&8) != 0) i++;
                if (i == 24) return (region.At(x,y),region.At(x,y+24));
            }
        }
        return null;
    }

    [Theory]
    [InlineData(12,1)]
    [InlineData(13,0)]
    [InlineData(101,530)]
    [InlineData(113,571)]
    [InlineData(424,870)]
    [InlineData(572,1116)]
    [InlineData(619,1220)]
    [InlineData(875,1642)]
    [InlineData(876,1643)]
    [InlineData(1550,2222)]
    [InlineData(1978,2444)]
    [InlineData(2371,2738)]
    [InlineData(2566,2858)]
    [InlineData(2215,2601)]
    [InlineData(882,1669)]
    [InlineData(2274,2552)]
    [InlineData(2274,2601)]
    public void EachContinentUsesItsOwnMainlineGrid(int map, int world)
    {
        var roads = Assert.IsType<RetailRoads>(RetailRoads.For(RetailTests.State(),map));
        var region = roads.Regions.First(r => r.World == world);
        var cell = Linked(region);
        var next = region.At(cell.X+1,cell.Y);
        Assert.Equal(2,roads.Route(cell,next,true).Count);
        Assert.Empty(roads.Route(cell,next with { Position = new(-1,-1) },true));
        Assert.Throws<OperationCanceledException>(() => roads.Route(cell,next,true,new(true)));
        Assert.Null(RetailRoads.For(RetailTests.State(false),map));
    }

    private static RetailRoads.Cell Linked(RetailRoads.Frame region)
    {
        var grid = region.Data.Value;
        foreach (var (tx,ty) in grid.Tiles())
        for (int y = Math.Max(ty,region.Top); y <= Math.Min(ty+127,region.Bottom); y++)
        for (int x = Math.Max(tx,region.Left); x <= Math.Min(tx+127,region.Right-1); x++)
            if ((grid.Flags(x,y)&5) == 5) return region.At(x,y);
        throw new InvalidDataException("Missing linked terrain");
    }

    [Fact]
    public void InsetWorldsAndTerrainNeverBecomeRoadConnections()
    {
        var state = RetailTests.State();
        var overview = RetailRoads.For(state,2274)!;
        var regions = overview.Regions.ToArray();
        Assert.NotEqual(regions[0].World,regions[1].World);
        Assert.Empty(overview.Route(Linked(regions[0]),Linked(regions[1]),true));
        var dragon = RetailRoads.For(state,1978)!;
        var cell = Linked(Assert.Single(dragon.Regions));
        Assert.Equal(cell,dragon.Nearest(cell.Position,true));
        Assert.False(cell.Painted);
        Assert.Empty(dragon.Route(cell,cell));
        Assert.Contains(dragon.Overlay(256,160,default),pixel => pixel != 0);
        Assert.Throws<OperationCanceledException>(() => dragon.Overlay(256,160,new(true)));
    }

    [Fact]
    public void CrossingsRespectCharacterAndDoNotDrawStraightLines()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var pin = atlas.World.Single(m=>m.Id == 84).Points.Single(p=>p.Id=="retail:STORMWIND_PORTAL_ROOM_LOWER");
        Assert.Empty(atlas.WalksFrom(pin,state));
        state.Sections["character"].Data!["faction"]="Alliance";
        Assert.Contains(atlas.WalksFrom(pin,state), p => p.Count > 1);
        Assert.Empty(atlas.WalksFrom(pin,RetailTests.State(false)));
        Assert.DoesNotContain(TravelMapPage.Create(pin,state,[]).SelectMany(p=>p.Lines),
            line => line.To == "retail:STORMWIND_MAGE_TOWER_ENTRANCE");
    }

    [Fact]
    public void BundledInstanceFloorsHaveExactJournalAndArtIdentity()
    {
        var atlas=RetailAtlas.For(RetailTests.State());
        int[] ids=[225,2494,2497,2498,2499,2529,2530,2533,2534,2588,2589,2590,2606,2607,2608,2609,2610];
        foreach(var id in ids)
        {
            var floor = Assert.Single(atlas.Floors,f=>f.Instance?.UiMapId==id);
            using var image = RetailMapImage.InstanceBackground(atlas,floor);
            Assert.NotNull(image);
            Assert.Equal(1002,image.Width);
            Assert.Equal(668,image.Height);
        }
        Assert.Null(RetailMapImage.InstanceBackground(atlas,atlas.World.First()));
    }

    [Fact]
    public void EveryRetailMapAndFloorHasReadableArtOrAnExplicitSourceGap()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        Assert.Equal(398, atlas.World.Count);
        Assert.Equal(355, atlas.Floors.Count(m => m.Instance!.Kind == "Dungeon"));
        Assert.Equal(314, atlas.Floors.Count(m => m.Instance!.Kind == "Raid"));
        Assert.Equal(1974, atlas.Maps.Where(map => atlas.StandaloneTerrain(map.Id) is null)
            .Select(map => map.Instance?.UiMapId ?? map.Id).Distinct().Count());
        Assert.Contains(atlas.Floors, m => m.Points.Count == 0 && m.Instance!.UiMapId == 351);
        var missing = new List<int>();
        var empty = new List<int>();
        foreach (var map in atlas.Maps)
        {
            var id = map.Instance?.UiMapId ?? map.Id;
            var standalone = atlas.StandaloneTerrain(map.Id) is not null;
            using var image = standalone ? RetailMapImage.UnpositionedTerrainOverview(state, map)
                : RetailMapImage.IndexedBackground(atlas, map);
            if (image == null)
            {
                Assert.False(standalone, $"Missing standalone Retail artwork for {id} ({map.Name})");
                if (atlas.FlightArt.ContainsKey(id) || atlas.PhasedBaseArt.ContainsKey(id)) empty.Add(id);
                else missing.Add(id);
                continue;
            }
            // A decoded placeholder or empty sheet must not count as coverage.
            var colours = new HashSet<int>();
            for (var y = 0; y < image.Height && colours.Count <= 16; y += image.Height / 64)
                for (var x = 0; x < image.Width; x += image.Width / 64)
                    colours.Add(image.GetPixel(x, y).ToArgb());
            Assert.True(colours.Count > 16, $"Blank Retail image for {id} ({map.Name})");
        }
        int[] phased = [14,17,18,62,70,81,174,179,198,241,249,418,582,590];
        int[] withoutIllustrations = [997,1158,1343,1515,1523,1614,1615,1643,1658,
            1705,1715,1724,1728,1762,2026,2063,2107,2252,2275,2668];
        Assert.Equal(phased, atlas.PhasedBaseArt.Keys.Order());
        Assert.All(phased, id => Assert.Null(atlas.Artwork(id)));
        Assert.Equal(withoutIllustrations, missing.Order());
        int[] filler = [1716,1834,1835,1837,1839,1841,1842,1844,1848,1849,1858,1859,1861,1863,
            1864,1865,1880,1881,1887,1889,1891,1894,1895,1896,1899,1900,1901,1909,1910,1914,2009,2010,2011,2012];
        Assert.Equal(filler, empty.Order());
        var root = Directory.CreateTempSubdirectory("retail-torghast-");
        try
        {
            foreach (var id in filler)
            {
                var map = Assert.Single(atlas.Maps, m => (m.Instance?.UiMapId ?? m.Id) == id);
                using var image = RetailMapImage.Create(map, root.FullName, out var build);
                Assert.Equal(atlas.Build, build);
                Assert.NotNull(image);
                var colours = (from x in Enumerable.Range(1, 23)
                               from y in Enumerable.Range(1, 23)
                               select image.GetPixel(x * image.Width / 24, y * image.Height / 24).ToArgb());
                Assert.True(colours.Distinct().Count() > 16, $"Blank revealed Retail image for {id}");
                Assert.DoesNotContain(map, atlas.World);
                Assert.Null(atlas.Hierarchy.Find(map.Id)?.Bounds);
            }
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void RetailRevealedMapsKeepTheirOwnArtworkFrames()
    {
        var atlas = RetailAtlas.For(RetailTests.State());
        int[] microMaps = [179,327,378,594,650,676,694,1181,1543,1603,1618,1619,1620,1621,1623,1627,1629,1631,
            1632,1636,1641,1648,1688,1689,1751,1752,1763,1764,1766,1767,1768,1771,1773,1774,1782,
            1793,1794,1801,1803,1804,1805,1808,1811,1888,1913,1960,1967,1968,1969,1979,2005,2090,2091];
        int[] adventureMaps = [1187,1188,1189,1190,1191,1192,1193,1194,1195,1196,1197,1198,1244,1245,
            1246,1247,1248,1249,1250,1251,1252,1253,1254,1255,1256,1257,1258,1259,1260,1261,1262,1263,
            1267,1268,1270,1271,1273,1275,1305,1306,1307,1308,1309,1310,1311,1312,1313,1314,1315,1316,
            1317,1318,1319,1320,1321,1322,1325,1327,1328,1329,1330,1396,1397,1398,1399,1400,1401,1402,
            1403,1405,2271,2272];
        var root = Directory.CreateTempSubdirectory("retail-revealed-maps-");
        try
        {
            foreach (var id in microMaps.Concat(adventureMaps))
            {
                var map = Assert.Single(atlas.BrowseMaps, map => map.Id == id && map.Instance is null);
                using var baseline = RetailMapImage.IndexedBackground(atlas, map);
                using var artwork = RetailMapImage.Create(map, root.FullName, out var build, out var minimap);
                Assert.NotNull(baseline);
                Assert.NotNull(artwork);
                Assert.Equal(atlas.Build, build);
                Assert.False(minimap);
                Assert.Equal(baseline.Size, artwork.Size);
                var changed = from x in Enumerable.Range(1, 23)
                              from y in Enumerable.Range(1, 23)
                              let column = x * artwork.Width / 24
                              let row = y * artwork.Height / 24
                              let before = baseline.GetPixel(column, row)
                              let after = artwork.GetPixel(column, row)
                              where Math.Abs(before.R - after.R) + Math.Abs(before.G - after.G)
                                  + Math.Abs(before.B - after.B) > 40
                              select after;
                Assert.True(changed.Any(), $"Missing revealed overlay for Retail map {id}");
            }
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(650, 674, 3851)]
    [InlineData(1189, 674, 3851)]
    [InlineData(1543, 1693, 4728)]
    [InlineData(1648, 1329, 4342)]
    [InlineData(1960, 1649, 4608)]
    public void RetailReviewedExplorationUsesItsOwnMapAndNativeOverlay(int mapId, int artId, int overlayId)
    {
        using var pack = GameFiles.Open($"Retail.RevealedMaps.{mapId % 4}.zip");
        Assert.NotNull(pack);
        using var archive = new System.IO.Compression.ZipArchive(pack);
        var entry = Assert.IsType<System.IO.Compression.ZipArchiveEntry>(archive.GetEntry($"{mapId}.json"));
        using var stream = entry.Open();
        using var receipt = System.Text.Json.JsonDocument.Parse(stream);
        var metadata = receipt.RootElement;
        Assert.Equal(mapId, metadata.GetProperty("mapId").GetInt32());
        Assert.Equal(artId, metadata.GetProperty("artId").GetInt32());
        Assert.Contains(overlayId, metadata.GetProperty("overlayIds").EnumerateArray().Select(value => value.GetInt32()));
        Assert.Contains(overlayId, metadata.GetProperty("revealReview").GetProperty("overlayIds")
            .EnumerateArray().Select(value => value.GetInt32()));
    }

    [Fact]
    public void LegacyMawArtworkUsesAllTwelveNativeDiscoveryLayers()
    {
        const int mapId = 1648;
        using var pack = GameFiles.Open("Retail.RevealedMaps.0.zip");
        Assert.NotNull(pack);
        using var archive = new System.IO.Compression.ZipArchive(pack);
        using var stream = archive.GetEntry($"{mapId}.json")!.Open();
        using var manifest = System.Text.Json.JsonDocument.Parse(stream);
        var receipt = manifest.RootElement;
        Assert.Equal(1329, receipt.GetProperty("artId").GetInt32());
        var layers = receipt.GetProperty("overlayIds").EnumerateArray().Select(value => value.GetInt32()).ToArray();
        Assert.Equal(Enumerable.Range(4341, 12).Concat(Enumerable.Range(4446, 6)), layers);
        var review = receipt.GetProperty("matchingDiscoveryLayers");
        Assert.Equal(1649, review.GetProperty("referenceArtId").GetInt32());
        Assert.Equal(
            new[] { (4343, 4609), (4344, 4610), (4345, 4611), (4347, 4612), (4350, 4615), (4352, 4617) },
            review.GetProperty("overlayIds").EnumerateObject()
                .Select(pair => (int.Parse(pair.Name, System.Globalization.CultureInfo.InvariantCulture), pair.Value.GetInt32())));

        var atlas = RetailAtlas.For(RetailTests.State());
        var map = Assert.Single(atlas.BrowseMaps, candidate => candidate.Id == mapId);
        using var image = RetailMapImage.Create(map, Path.GetTempPath(), out var build, out var minimap);
        Assert.Equal(atlas.Build, build);
        Assert.False(minimap);
        Assert.NotNull(image);
        Assert.Equal(new System.Drawing.Size(1920, 1280), image.Size);
        Assert.InRange(image.GetPixel(110, 85).R, 101, 109);
        Assert.InRange(image.GetPixel(881, 718).G, 109, 117);
    }

    [Theory]
    [InlineData(2472, 1987, 1002, 668, 12)]
    [InlineData(2509, 2019, 1920, 1280, 150)]
    [InlineData(2599, 2099, 1002, 668, 12)]
    [InlineData(2600, 2101, 1002, 668, 12)]
    public void RetailStandardMapsRenderTheirCompleteOriginalTileGrids(int id, int artId, int width, int height, int tiles)
    {
        var atlas = RetailAtlas.For(RetailTests.State());
        var map = Assert.Single(atlas.BrowseMaps, map => map.Id == id && map.Instance is null);
        Assert.Equal(artId, atlas.BaseArtId(map.Id));
        using var source = GameFiles.Open($"Retail.FlightMaps.{id}.json");
        Assert.NotNull(source);
        using var receipt = System.Text.Json.JsonDocument.Parse(source);
        var data = receipt.RootElement;
        Assert.Equal(atlas.Build, data.GetProperty("build").GetString());
        var grid = data.GetProperty("sources").EnumerateArray().ToArray();
        Assert.Equal(tiles, grid.Length);
        Assert.All(grid, tile => Assert.StartsWith($"casc://wow/{atlas.Build}/", tile.GetProperty("url").GetString()));
        Assert.Equal(tiles, grid.Select(tile => (tile.GetProperty("x").GetInt32(), tile.GetProperty("y").GetInt32())).Distinct().Count());
        using var artwork = RetailMapImage.Create(map, Path.GetTempPath(), out var build, out var minimap);
        Assert.NotNull(artwork);
        Assert.Equal(atlas.Build, build);
        Assert.False(minimap);
        Assert.Equal(new System.Drawing.Size(width, height), artwork.Size);
    }

    [Fact]
    public void RetailGilneasAlternatePaintsTheCompleteNativeNorthgateGrid()
    {
        using var pack = GameFiles.Open("Retail.phase-art.zip");
        Assert.NotNull(pack);
        using var archive = new System.IO.Compression.ZipArchive(pack);
        var entry = Assert.IsType<System.IO.Compression.ZipArchiveEntry>(
            archive.GetEntry("179-216.revealed.json"));
        using var stream = entry.Open();
        using var manifest = System.Text.Json.JsonDocument.Parse(stream);
        var receipt = manifest.RootElement;
        Assert.Equal(179, receipt.GetProperty("mapId").GetInt32());
        Assert.Equal(216, receipt.GetProperty("artId").GetInt32());
        var grid = Assert.Single(receipt.GetProperty("overlayGridCorrections").EnumerateArray());
        Assert.Equal(2799, grid.GetProperty("overlayId").GetInt32());
        Assert.Equal(new[] { 250, 298 }, grid.GetProperty("declaredSize").EnumerateArray().Select(value => value.GetInt32()));
        Assert.Equal(new[] { 282, 298 }, grid.GetProperty("paintedSize").EnumerateArray().Select(value => value.GetInt32()));
        Assert.Equal(new[] { (438552, 0, 0), (438553, 1, 0), (438554, 0, 1), (438555, 1, 1) },
            grid.GetProperty("tiles").EnumerateArray().Select(tile =>
                (tile.GetProperty("fileId").GetInt32(), tile.GetProperty("column").GetInt32(), tile.GetProperty("row").GetInt32())));
        var tileIds = receipt.GetProperty("tileSources").EnumerateArray().Select(row => row[0].GetInt32()).ToArray();
        Assert.All(new[] { 438552, 438553, 438554, 438555 }, id => Assert.Contains(id, tileIds));

        using var rendered = RetailMapImage.AlternateBackground(RetailAtlas.For(RetailTests.State()), 179, 216);
        Assert.NotNull(rendered);
        Assert.Equal(new System.Drawing.Size(1002, 668), rendered.Size);
        Assert.InRange(rendered.GetPixel(740, 102).R, 78, 91);
        Assert.InRange(rendered.GetPixel(510, 270).R, 138, 145);
    }

    [Theory]
    [InlineData(62, "Teldrassil shown", 2)]
    [InlineData(1309, "Teldrassil shown", 1)]
    [InlineData(1364, "Frozen Seas", 1)]
    [InlineData(423, "North to West Track", 4)]
    [InlineData(423, "North Track", 4)]
    [InlineData(423, "East Track", 4)]
    [InlineData(423, "East to North Track", 4)]
    [InlineData(1527, "Aqir assault", 3)]
    [InlineData(1527, "Black Empire assault", 3)]
    [InlineData(1527, "Amathet assault", 3)]
    [InlineData(1530, "Mantid assault", 3)]
    [InlineData(1530, "Black Empire assault", 3)]
    [InlineData(1530, "Mogu assault", 3)]
    [InlineData(1525, "After The Master of Lies", 1)]
    [InlineData(1688, "After The Master of Lies", 1)]
    [InlineData(1735, "Passage open", 1)]
    [InlineData(1960, "Altar of Domination", 1)]
    [InlineData(2248, "Siren Isle inset", 1)]
    [InlineData(2271, "Siren Isle inset", 1)]
    [InlineData(2647, "Jan'alai's Refuge", 1)]
    [InlineData(577, "Iron Worldbreaker", 1)]
    [InlineData(714, "Marksmanship Hunter scenario", 2)]
    [InlineData(714, "Death Knight scenario", 2)]
    [InlineData(2292, "After the platform falls", 1)]
    public void RetailConditionalArtworkUsesTheSelectedFrameAndExactClient(int uiMapId, string label, int optionCount)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.BrowseMaps, map => (map.Instance?.UiMapId ?? map.Id) == uiMapId);
        var versions = RetailMapImage.ConditionalArtwork(state, map);
        Assert.Equal(optionCount, versions.Count);
        var version = Assert.Single(versions, choice => choice.Label == label);
        Assert.Equal(label, version.Label);
        using var baseline = RetailMapImage.IndexedBackground(atlas, map);
        using var conditional = RetailMapImage.ConditionalBackground(state, map, version);
        Assert.NotNull(baseline);
        Assert.NotNull(conditional);
        Assert.Equal(baseline.Size, conditional.Size);
        var changed = from x in Enumerable.Range(1, 47)
                      from y in Enumerable.Range(1, 47)
                      let column = x * baseline.Width / 48
                      let row = y * baseline.Height / 48
                      let before = baseline.GetPixel(column, row)
                      let after = conditional.GetPixel(column, row)
                      where Math.Abs(before.R - after.R) + Math.Abs(before.G - after.G)
                          + Math.Abs(before.B - after.B) > 40
                      select after;
        Assert.NotEmpty(changed);
        Assert.Empty(RetailMapImage.ConditionalArtwork(RetailTests.State(false), map));
        Assert.Null(RetailMapImage.ConditionalBackground(state, map with { SourceUrl = "" }, version));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.ConditionalBackground(state, map, version));
    }

    [Theory]
    [InlineData(943, 54425, 54426, "High Perch", 506, 330, 88, 216)]
    [InlineData(943, 54427, 54429, "Circle of Elements", 705, 317, 73, 185)]
    [InlineData(943, 54432, 54433, "Newstead", 386, 267, 81, 186)]
    [InlineData(1044, 54425, 54426, "High Perch", 506, 330, 88, 216)]
    [InlineData(1044, 54427, 54429, "Circle of Elements", 705, 317, 73, 185)]
    [InlineData(1044, 54432, 54433, "Newstead", 386, 267, 81, 186)]
    public void RetailStromgardeFootholdArtworkRetainsEachFactionOnItsOriginalFrame(
        int id, int hordeCondition, int allianceCondition, string name, int x, int y, int hordeRed, int allianceRed)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.BrowseMaps, candidate => candidate.Id == id && candidate.Instance is null);
        var options = RetailMapImage.ConditionalArtwork(state, map);
        Assert.Equal(6, options.Count);
        var horde = Assert.Single(options, option => option.ConditionId == hordeCondition);
        var alliance = Assert.Single(options, option => option.ConditionId == allianceCondition);
        Assert.Equal(name + " · Horde", horde.Label);
        Assert.Equal(name + " · Alliance", alliance.Label);
        Assert.Equal((968, 968), (horde.ArtId, alliance.ArtId));

        using var hordeArt = RetailMapImage.ConditionalBackground(state, map, horde);
        using var allianceArt = RetailMapImage.ConditionalBackground(state, map, alliance);
        Assert.NotNull(hordeArt);
        Assert.NotNull(allianceArt);
        Assert.Equal(new System.Drawing.Size(1002, 668), hordeArt.Size);
        Assert.Equal(hordeArt.Size, allianceArt.Size);
        Assert.InRange(hordeArt.GetPixel(x, y).R, hordeRed - 4, hordeRed + 4);
        Assert.InRange(allianceArt.GetPixel(x, y).R, allianceRed - 4, allianceRed + 4);

        var other = Assert.Single(atlas.BrowseMaps, candidate => candidate.Id == (id == 943 ? 1044 : 943));
        Assert.Null(RetailMapImage.ConditionalBackground(state, other, horde));
        Assert.Null(RetailMapImage.ConditionalBackground(RetailTests.State(false), map, horde));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.ConditionalBackground(state, map, alliance));
    }

    [Theory]
    [InlineData(62, 1176, 66907, "Darkshore platform (phase 12608)", 477, 90, 80, 199)]
    [InlineData(2431, 1957, 136072, "Lower Coreway", 162, 435, 136, 118)]
    public void RetailConditionalArtworkPreservesItsNativeBaseAndCoordinates(
        int id, int artId, int condition, string label, int x, int y, int before, int after)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.BrowseMaps, choice => (choice.Instance?.UiMapId ?? choice.Id) == id);
        var variant = Assert.Single(RetailMapImage.ConditionalArtwork(state, map), choice => choice.ConditionId == condition);
        Assert.Equal(artId, variant.ArtId);
        Assert.Equal(label, variant.Label);
        using var baseline = atlas.AlternateArtwork(id).Any(alternate => alternate.ArtId == artId)
            ? RetailMapImage.AlternateBackground(atlas, id, artId)
            : RetailMapImage.IndexedBackground(atlas, map);
        using var artwork = RetailMapImage.ConditionalBackground(state, map, variant);
        Assert.NotNull(baseline);
        Assert.NotNull(artwork);
        Assert.Equal(new System.Drawing.Size(1002, 668), artwork.Size);
        Assert.Equal(baseline.Size, artwork.Size);
        Assert.InRange(baseline.GetPixel(x, y).R, before - 4, before + 4);
        Assert.InRange(artwork.GetPixel(x, y).R, after - 4, after + 4);
        Assert.Null(RetailMapImage.ConditionalBackground(state, map, variant with { ArtId = artId + 1 }));
        Assert.Empty(RetailMapImage.ConditionalArtwork(RetailTests.State(false), map));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.ConditionalBackground(state, map, variant));
    }

    [Theory]
    [InlineData(525, 3753, 28705, 34199, 480, 488)]
    [InlineData(539, 3752, 28714, 34198, 297, 112)]
    public void RetailDraenorShowsUnbuiltTerrainAndSeparateGarrisonArtwork(
        int id, int terrainOverlay, int garrisonCondition, int shipyardCondition, int x, int y)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.BrowseMaps, candidate => candidate.Id == id);
        var versions = RetailMapImage.ConditionalArtwork(state, map);
        Assert.Equal(new[] { garrisonCondition, shipyardCondition }, versions.Select(version => version.ConditionId));
        using var pack = GameFiles.Open($"Retail.RevealedMaps.{id % 4}.zip");
        Assert.NotNull(pack);
        using var archive = new System.IO.Compression.ZipArchive(pack);
        using var entry = archive.GetEntry($"{id}.json")!.Open();
        using var receipt = System.Text.Json.JsonDocument.Parse(entry);
        Assert.Equal(terrainOverlay, receipt.RootElement.GetProperty("baseTerrainOverlay").GetProperty("overlayId").GetInt32());

        var directory = Directory.CreateTempSubdirectory("retail-draenor-art-");
        try
        {
            using var standard = RetailMapImage.Create(map, directory.FullName);
            using var garrison = RetailMapImage.ConditionalBackground(state, map, versions[0]);
            using var shipyard = RetailMapImage.ConditionalBackground(state, map, versions[1]);
            Assert.NotNull(standard);
            Assert.NotNull(garrison);
            Assert.NotNull(shipyard);
            Assert.Equal(standard.Size, garrison.Size);
            Assert.Equal(standard.Size, shipyard.Size);
            Assert.NotEqual(standard.GetPixel(x, y), garrison.GetPixel(x, y));
            Assert.Contains(Enumerable.Range(0, shipyard.Height / 10).SelectMany(row =>
                    Enumerable.Range(0, shipyard.Width / 10).Select(column => (X: column * 10, Y: row * 10))),
                point => Math.Abs(garrison.GetPixel(point.X, point.Y).R - shipyard.GetPixel(point.X, point.Y).R) > 24);
            var other = Assert.Single(atlas.BrowseMaps, candidate => candidate.Id == (id == 525 ? 539 : 525));
            Assert.Null(RetailMapImage.ConditionalBackground(state, other, versions[0]));
            Assert.Null(RetailMapImage.ConditionalBackground(RetailTests.State(false), map, versions[0]));
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData(1525, 4301, 84602, 3730768, 3730776, 864, 164)]
    [InlineData(1688, 4301, 84602, 3730768, 3730776, 864, 164)]
    [InlineData(2025, 4808, 101044, 4696563, 4696586, 1431, 1041)]
    public void RetailStandardArtworkUsesTheReviewedNativeTerrainGrid(
        int id, int overlayId, int conditionId, int firstTile, int lastTile, int x, int y)
    {
        var atlas = RetailAtlas.For(RetailTests.State());
        var map = Assert.Single(atlas.BrowseMaps, candidate => candidate.Id == id && candidate.Instance is null);
        using var pack = GameFiles.Open($"Retail.RevealedMaps.{id % 4}.zip");
        Assert.NotNull(pack);
        using var archive = new System.IO.Compression.ZipArchive(pack);
        using var entry = archive.GetEntry($"{id}.json")!.Open();
        using var receipt = System.Text.Json.JsonDocument.Parse(entry);
        var grid = receipt.RootElement.GetProperty("baseTerrainOverlay");
        Assert.Equal(overlayId, grid.GetProperty("overlayId").GetInt32());
        Assert.Equal(conditionId, grid.GetProperty("playerConditionId").GetInt32());
        var tileIds = receipt.RootElement.GetProperty("tileSources").EnumerateArray().Select(tile => tile[0].GetInt32());
        Assert.Equal(Enumerable.Range(firstTile, lastTile - firstTile + 1),
            tileIds.Where(tile => tile >= firstTile && tile <= lastTile));

        using var packedImage = archive.GetEntry($"{id}.jpg")!.Open();
        using var imageBytes = new MemoryStream();
        packedImage.CopyTo(imageBytes);
        imageBytes.Position = 0;
        using var expected = new System.Drawing.Bitmap(imageBytes);
        var directory = Directory.CreateTempSubdirectory("retail-reviewed-terrain-");
        try
        {
            using var displayed = RetailMapImage.Create(map, directory.FullName, out var build, out var minimap);
            Assert.NotNull(displayed);
            Assert.Equal(atlas.Build, build);
            Assert.False(minimap);
            Assert.Equal(expected.Size, displayed.Size);
            Assert.Equal(expected.GetPixel(x, y), displayed.GetPixel(x, y));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void RetailTorghastOverlaysRetainPaintedTilesFromPaddedGrids()
    {
        using var pack = GameFiles.Open("Retail.RevealedMaps.0.zip");
        Assert.NotNull(pack);
        using var archive = new System.IO.Compression.ZipArchive(pack);
        foreach (var (mapId, overlayId) in new[] { (1804, "4430"), (1888, "4578") })
        {
            var entry = Assert.IsType<System.IO.Compression.ZipArchiveEntry>(archive.GetEntry($"{mapId}.json"));
            using var stream = entry.Open();
            using var receipt = System.Text.Json.JsonDocument.Parse(stream);
            Assert.Equal(mapId, receipt.RootElement.GetProperty("mapId").GetInt32());
            var size = receipt.RootElement.GetProperty("paintedOverlaySizes").GetProperty(overlayId);
            Assert.Equal(new[] { 754, 2080 }, size.EnumerateArray().Select(value => value.GetInt32()));
        }
    }

    [Theory]
    [InlineData(504, 521, 3564, 3565)]
    [InlineData(516, 533, 3580, 3574)]
    public void IsleOfThunderRevealsBothCampsOnEachOriginalFrame(int id, int art, int violetRise, int dawnseeker)
    {
        var atlas = RetailAtlas.For(RetailTests.State());
        var map = Assert.Single(atlas.Maps, map => map.Id == id && map.Instance is null);
        using var pack = GameFiles.Open("Retail.RevealedMaps.0.zip");
        using var archive = new System.IO.Compression.ZipArchive(pack!);
        using var input = archive.GetEntry($"{id}.json")!.Open();
        using var receipt = System.Text.Json.JsonDocument.Parse(input);
        Assert.Equal(art, receipt.RootElement.GetProperty("artId").GetInt32());
        var camps = receipt.RootElement.GetProperty("factionCampOverlays").EnumerateArray()
            .ToDictionary(camp => camp.GetProperty("name").GetString()!);
        Assert.Equal(2, camps.Count);
        Assert.Equal(violetRise, camps["Violet Rise"].GetProperty("overlayId").GetInt32());
        Assert.Equal(dawnseeker, camps["Dawnseeker Promontory"].GetProperty("overlayId").GetInt32());
        using var image = RetailMapImage.Create(map, Path.GetTempPath(), out var build, out var minimap);
        Assert.NotNull(image);
        Assert.Equal(atlas.Build, build);
        Assert.False(minimap);
        Assert.Equal((1002, 668), (image.Width, image.Height));
    }

    [Theory]
    [InlineData(76, 39829)]
    [InlineData(1317, 45887)]
    [InlineData(108, 39880)]
    [InlineData(194, 40510)]
    [InlineData(91, 39853)]
    [InlineData(92, 39854)]
    [InlineData(93, 39855)]
    [InlineData(112, 39884)]
    [InlineData(397, 42321)]
    [InlineData(519, 42921)]
    [InlineData(623, 43368)]
    [InlineData(837, 44438)]
    [InlineData(943, 44842)]
    [InlineData(1044, 45325)]
    [InlineData(1045, 45326)]
    [InlineData(1203, 45765)]
    [InlineData(1332, 45904)]
    [InlineData(1333, 45905)]
    [InlineData(1338, 45910)]
    [InlineData(1339, 45911)]
    [InlineData(1366, 46027)]
    [InlineData(1383, 46674)]
    [InlineData(1537, 47602)]
    [InlineData(1576, 47928)]
    [InlineData(2162, 67076)]
    [InlineData(1960, 64460)]
    [InlineData(2070, 66589)]
    [InlineData(2146, 66948)]
    [InlineData(2228, 67436)]
    [InlineData(2257, 67564)]
    [InlineData(2372, 68436)]
    [InlineData(2451, 68820)]
    [InlineData(2716, 70122)]
    [InlineData(2717, 70123)]
    [InlineData(2718, 70124)]
    public void RetailTerrainArtworkKeepsTheAuthoredZoneViews(int id, int assignment)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.Maps, m => m.Id == id && m.Instance is null);
        var source = Assert.IsType<RetailAtlas.MinimapSource>(atlas.TerrainArtworkVersion(id));
        Assert.Equal(assignment, source.AssignmentId);
        Assert.Null(atlas.MinimapArtworkSource(id));
        Assert.True(RetailMapImage.HasTerrainArtworkVersion(state, map));
        Assert.False(RetailMapImage.HasTerrainArtworkVersion(RetailTests.State(false), map));
        Assert.Null(RetailMapImage.TerrainArtworkBackground(state, map with { SourceUrl = "" }));
        Assert.Null(RetailMapImage.TerrainArtworkBackground(RetailTests.State(false), map));
        using var terrain = RetailMapImage.TerrainArtworkBackground(state, map);
        using var illustration = RetailMapImage.IndexedBackground(atlas, map);
        Assert.NotNull(terrain);
        Assert.NotNull(illustration);
        Assert.Equal((1002, 668), (terrain.Width, terrain.Height));
        Assert.NotEqual(illustration.GetPixel(illustration.Width / 2, illustration.Height / 2), terrain.GetPixel(501, 334));
    }

    [Theory]
    [InlineData(14, 943, "Battle for Stromgarde · Horde")]
    [InlineData(14, 1044, "Battle for Stromgarde · Alliance")]
    [InlineData(14, 2372, "Rise of the Red Dawn")]
    [InlineData(14, 2451, "Catch Up Experience")]
    [InlineData(62, 1203, "Battle for Darkshore · Alliance")]
    [InlineData(62, 1332, "Battle for Darkshore · Horde")]
    [InlineData(62, 1333, "Warfront introduction · Horde")]
    [InlineData(62, 1338, "In Darkest Night")]
    [InlineData(91, 1537, "Korrak's Revenge")]
    [InlineData(91, 2162, "The Old Frostwolf")]
    [InlineData(112, 397, "Rated Eye of the Storm")]
    [InlineData(1576, 519, "Original battleground")]
    [InlineData(1339, 92, "Original battleground")]
    [InlineData(1366, 93, "Original battleground")]
    [InlineData(1366, 837, "Arathi Blizzard")]
    [InlineData(1366, 1383, "Legacy Comp Stomp")]
    [InlineData(25, 623, "Southshore vs. Tarren Mill")]
    [InlineData(18, 2070, "Return to Lordaeron")]
    [InlineData(1543, 1960, "Shadowlands introduction")]
    public void RetailStoryZonesGroupUnderTheirGeographicMap(int geographic, int alternate, string label)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        Assert.Equal(geographic, atlas.GeographicMapId(alternate));
        Assert.Contains(new RetailAtlas.MapVersion(alternate, label), atlas.Versions(geographic));
        Assert.Equal(atlas.Versions(geographic), atlas.Versions(alternate));
        Assert.Contains(atlas.LocationReferenceLinks, link => link.MapId == alternate);
        var objective = new MapPoi("quest", alternate, "Sourced quest objective", "Quest", .5, .5,
            "Fixture", "https://example.test/quest");
        Assert.Null(atlas.ProjectAdviceLocation(state, objective, geographic));
    }

    [Fact]
    public void JainaLorewalkingViewsKeepTheGeographicNamesAndExactFrames()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var summit = Assert.Single(atlas.Floors, map => map.Instance?.UiMapId == 329);
        Assert.Equal(summit.Id, atlas.GeographicMapId(2716));
        Assert.Contains(new RetailAtlas.MapVersion(2716, "Jaina Lorewalking"), atlas.Versions(summit.Id));
        Assert.Equal(2717, atlas.GeographicMapId(2718));
        Assert.Equal(new[] { 2717, 2718 }, atlas.Versions(2718).Select(version => version.MapId));
        Assert.All(new[] { 2716, 2717, 2718 }, id => Assert.Contains(atlas.LocationReferenceLinks, link => link.MapId == id));
        var ruins = new MapPoi("ruins", 2718, "Sourced quest objective", "Quest", .5, .5, "Fixture", "https://example.test/theramore");
        Assert.True(ruins.Valid);
        Assert.Null(atlas.ProjectAdviceLocation(state, ruins, 2717));
        Assert.Null(atlas.Hierarchy.Project(new(.5, .5), 2716, summit.Id));
    }

    [Fact]
    public void RetailTakRethanAbyssKeepsItsIllustrationAndPreviewsItsCaverns()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.Maps, m => m.Id == 2259);
        var alternate = Assert.Single(atlas.Maps, m => m.Id == 2314);
        var source = Assert.IsType<RetailAtlas.MinimapSource>(atlas.TerrainArtworkVersion(map.Id));
        Assert.Equal((2689, 5363899), (source.GameMapId, source.WdtFileId));
        Assert.Equal(new[] { 69186, 69187, 69188 }, source.ModelAssignmentIds);
        Assert.Equal(1856, atlas.BaseArtId(map.Id));
        Assert.Null(atlas.MinimapArtworkSource(map.Id));
        Assert.True(RetailMapImage.HasTerrainArtworkVersion(state, map));
        Assert.False(RetailMapImage.HasTerrainArtworkVersion(state, alternate));
        Assert.False(RetailMapImage.HasTerrainArtworkVersion(RetailTests.State(false), map));
        var previews = RetailMapImage.TerrainDetails(state, map);
        Assert.Contains(previews, preview => preview.AreaId == 15327 && preview.Source.GameMapId == 2768);
        var flooded = Assert.Single(previews, preview => preview.AreaId == 15008);
        Assert.Equal((2689, 5363899), (flooded.Source.GameMapId, flooded.Source.WdtFileId));
        Assert.DoesNotContain(RetailMapImage.TerrainDetails(state, alternate), preview => preview.AreaId == 15008);
        using var terrain = RetailMapImage.TerrainArtworkBackground(state, map);
        using var illustration = RetailMapImage.IndexedBackground(atlas, map);
        Assert.NotNull(terrain);
        Assert.NotNull(illustration);
        Assert.Equal((1002, 668), (terrain.Width, terrain.Height));
        Assert.NotEqual(illustration.GetPixel(530, 185), terrain.GetPixel(530, 185));
        Assert.InRange(terrain.GetPixel(534, 117).G, 85, 110);
    }

    [Fact]
    public void ArdenwealdCanPreviewTheNativeAdventureMapWithoutSharingItsCoordinates()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var world = Assert.Single(atlas.Maps, map => map.Id == 1565);
        var adventure = Assert.Single(atlas.Maps, map => map.Id == 1643);
        var source = atlas.TerrainPreview(world.Id);
        Assert.NotNull(source);
        Assert.Equal((1643, 49648, 2222, 2852007),
            (source.Value.MapId, source.Value.Source.AssignmentId, source.Value.Source.GameMapId, source.Value.Source.WdtFileId));
        Assert.DoesNotContain(atlas.Versions(world.Id), version => version.MapId == adventure.Id);
        Assert.Equal(1643, atlas.GeographicMapId(adventure.Id));
        Assert.True(RetailMapImage.HasTerrainArtworkVersion(state, world));
        Assert.False(RetailMapImage.HasTerrainArtworkVersion(RetailTests.State(false), world));
        using var terrain = RetailMapImage.TerrainArtworkBackground(state, world);
        using var original = RetailMapImage.MinimapBackground(atlas, adventure);
        Assert.NotNull(terrain);
        Assert.NotNull(original);
        Assert.Equal(original.Size, terrain.Size);
        Assert.Equal(original.GetPixel(501, 334), terrain.GetPixel(501, 334));
    }

    [Fact]
    public void RetailGroupsTheChillsReachArtworkWithoutMergingItsMapIdentities()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var minimap = Assert.Single(atlas.BrowseMaps, map => map.Id == 1715);
        var illustration = Assert.Single(atlas.BrowseMaps, map => map.Id == 1717);
        RetailAtlas.MapVersion[] choices = [new(1715, "Client minimap"), new(1717, "Chill's Reach")];
        Assert.Equal(choices, RetailMapImage.RelatedIllustratedVersions(state, minimap));
        Assert.Equal(choices, RetailMapImage.RelatedIllustratedVersions(state, illustration));
        Assert.Empty(RetailMapImage.RelatedIllustratedVersions(RetailTests.State(false), minimap));
        Assert.Empty(RetailMapImage.RelatedIllustratedVersions(state, minimap with { SourceUrl = "" }));
        Assert.Empty(atlas.Versions(minimap.Id));
        Assert.Equal(illustration.Id, atlas.GeographicMapId(minimap.Id));
        Assert.Equal(illustration.Id, atlas.GeographicMapId(illustration.Id));
        Assert.Equal(atlas.Hierarchy.Find(illustration.Id)?.ParentMapId, atlas.Hierarchy.Find(minimap.Id)?.ParentMapId);
        Assert.Null(atlas.Hierarchy.Project(new(.2, .3), illustration.Id, minimap.Id));
        Assert.Null(atlas.MatchingTerrainIllustration(1515));
        Assert.Null(atlas.MatchingTerrainIllustration(2668));
    }

    [Fact]
    public void RetailTorghastOverviewOffersItsMatchingMortregarIllustration()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var overview = Assert.Single(atlas.BrowseMaps, map => map.Id == 1762);
        var illustration = Assert.Single(atlas.BrowseMaps, map => map.Id == 1987);
        RetailAtlas.MapVersion[] choices = [new(1762, "Client minimap"), new(1987, "Mort'regar illustration")];

        Assert.Equal(choices, RetailMapImage.RelatedIllustratedVersions(state, overview));
        Assert.Equal(choices, RetailMapImage.RelatedIllustratedVersions(state, illustration));
        Assert.Empty(RetailMapImage.RelatedIllustratedVersions(RetailTests.State(false), overview));
        Assert.Equal(illustration.Id, atlas.GeographicMapId(overview.Id));
        Assert.Equal(illustration.Id, atlas.GeographicMapId(illustration.Id));
        Assert.Null(atlas.Hierarchy.Project(new(.2, .3), illustration.Id, overview.Id));
        using var terrain = RetailMapImage.MinimapBackground(atlas, overview);
        using var authored = RetailMapImage.IndexedBackground(atlas, illustration);
        Assert.NotNull(terrain);
        Assert.NotNull(authored);
        Assert.Equal((1002, 668), (terrain.Width, terrain.Height));
        Assert.Equal((1920, 1280), (authored.Width, authored.Height));

        state.Sections["client"].Data!["build"] = "71585";
        Assert.Empty(RetailMapImage.RelatedIllustratedVersions(state, overview));
    }

    [Fact]
    public void RetailGreatSeaKeepsItsOwnIdentityAndOffersTheMatchingContinentIllustration()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var sea = Assert.Single(atlas.BrowseMaps, map => map.Id == 2668);
        Assert.Equal(13, atlas.MatchingContinentArtwork(sea.Id));
        Assert.Equal(sea.Id, atlas.GeographicMapId(sea.Id));
        Assert.Empty(atlas.Versions(sea.Id));
        Assert.Null(RetailMapImage.ContinentArtworkBackground(RetailTests.State(false), sea));
        Assert.Null(RetailMapImage.ContinentArtworkBackground(state, sea with { SourceUrl = "" }));

        var (illustration, label) = Assert.IsType<(System.Drawing.Bitmap Image, string Label)>(
            RetailMapImage.ContinentArtworkBackground(state, sea));
        using (illustration)
        using (var continent = RetailMapImage.FlightBackground(atlas, 13))
        {
            Assert.Equal("Eastern Kingdoms illustration", label);
            Assert.NotNull(continent);
            Assert.Equal(continent.Size, illustration.Size);
            Assert.Equal(continent.GetPixel(300, 450), illustration.GetPixel(300, 450));
        }

        Assert.True(RetailMapImage.HasTerrainArtworkVersion(state, sea));
        using var terrain = RetailMapImage.TerrainArtworkBackground(state, sea);
        Assert.NotNull(terrain);
        Assert.Equal((3006, 2004), (terrain.Width, terrain.Height));
    }

    [Fact]
    public void RetailMinimapArtworkFillsOnlyItsOwnUnlinkedFrames()
    {
        var atlas = RetailAtlas.For(RetailTests.State());
        var root = Directory.CreateTempSubdirectory("retail-minimap-art-");
        try
        {
            foreach (var (id, assignment, world) in new[] { (1515, 47530, 2164), (1643, 49648, 2222),
                         (1715, 51048, 2368), (1762, 52474, 2162), (2063, 66442, 2444), (2668, 69857, 0) })
            {
                var map = Assert.Single(atlas.Maps, m => (m.Instance?.UiMapId ?? m.Id) == id);
                var source = Assert.IsType<RetailAtlas.MinimapSource>(atlas.MinimapArtworkSource(id));
                Assert.Equal((assignment, world), (source.AssignmentId, source.GameMapId));
                Assert.Equal(id == 2668, source.ExtendsPastTileGrid);
                Assert.False(atlas.FlightArt.ContainsKey(id));
                Assert.False(atlas.PhasedBaseArt.ContainsKey(id));
                Assert.Null(RetailMapImage.IndexedBackground(atlas, map));
                Assert.Null(RetailMapImage.MinimapBackground(atlas, map with { SourceUrl = "" }));
                using var image = RetailMapImage.Create(map, root.FullName, out var build, out var minimap);
                Assert.True(minimap);
                Assert.Equal(atlas.Build, build);
                var label = id == 2668 ? "Partial minimap imagery" : "Minimap imagery";
                Assert.Equal($"{label} · {atlas.Build}", RetailMapImage.MapNotice(atlas, map, build));
                Assert.NotNull(image);
                Assert.Equal(id is 2063 or 2668 ? (3006, 2004) : (1002, 668), (image.Width, image.Height));
                var colours = from x in Enumerable.Range(1, 23)
                              from y in Enumerable.Range(1, 23)
                              select image.GetPixel(x * image.Width / 24, y * image.Height / 24).ToArgb();
                Assert.True(colours.Distinct().Count() > 16);
                if (source.ExtendsPastTileGrid)
                {
                    // This footprint extends beyond both horizontal edges of the WDT.
                    foreach (var x in new[] { 0, image.Width - 1 })
                    {
                        var margin = image.GetPixel(x, image.Height / 2);
                        Assert.InRange(margin.R, 17, 25);
                        Assert.InRange(margin.G, 20, 28);
                        Assert.InRange(margin.B, 20, 28);
                    }
                }
            }

            var linked = atlas.World.Single(m => m.Id == 1565);
            Assert.Null(RetailMapImage.MinimapBackground(atlas, linked));
            foreach (var (id, count, world) in new[] { (1009, 9, 1642), (1614, 87, 2162), (1656, 153, 2162), (1659, 80, 2162),
                         (1661, 80, 2162), (1705, 20, 2162), (1720, 60, 2354) })
            {
                var map = Assert.Single(atlas.Maps, m => (m.Instance?.UiMapId ?? m.Id) == id);
                var source = Assert.IsType<RetailAtlas.MinimapSource>(atlas.MinimapArtworkSource(id));
                Assert.Null(source.AssignmentId);
                Assert.Equal(world, source.GameMapId);
                Assert.Equal(count, source.ModelAssignmentIds?.Length);
                var hasIllustration = id is 1009 or 1656 or 1659 or 1661 or 1720;
                using var illustration = RetailMapImage.IndexedBackground(atlas, map);
                Assert.Equal(hasIllustration, illustration is not null);
                Assert.Null(RetailMapImage.MinimapBackground(atlas, map with { SourceUrl = "" }));
                using var image = RetailMapImage.Create(map, root.FullName, out var build, out var minimap);
                Assert.Equal(!hasIllustration, minimap);
                Assert.Equal(atlas.Build, build);
                Assert.NotNull(image);
                Assert.Equal(id == 1656 ? (1920, 1280) : (1002, 668), (image.Width, image.Height));
                Assert.Equal(hasIllustration, RetailMapImage.HasIllustrationMinimapVersion(RetailTests.State(), map));
                Assert.False(RetailMapImage.HasIllustrationMinimapVersion(RetailTests.State(false), map));
                if (hasIllustration)
                {
                    Assert.Null(RetailMapImage.IndexedBackground(atlas, map with { SourceUrl = "" }));
                    Assert.Null(RetailMapImage.MapNotice(atlas, map, hasVerifiedArtwork: true));
                }
                else
                    Assert.Equal($"Partial minimap imagery · {atlas.Build}", RetailMapImage.MapNotice(atlas, map, build));
                if (id == 1009)
                {
                    Assert.InRange(image.GetPixel(711, 237).R, 110, 140);
                    Assert.InRange(image.GetPixel(445, 563).R, 130, 170);
                    using var modelMinimap = RetailMapImage.MinimapBackground(atlas, map);
                    Assert.NotNull(modelMinimap);
                    Assert.InRange(modelMinimap.GetPixel(680, 93).R, 100, 120);
                    Assert.InRange(modelMinimap.GetPixel(725, 130).R, 16, 25);
                }
                if (id == 1614)
                {
                    Assert.Equal("JT_New_A", map.Name);
                    Assert.InRange(image.GetPixel(546, 182).R, 56, 76);
                    Assert.InRange(image.GetPixel(532, 550).R, 95, 125);
                    Assert.InRange(image.GetPixel(80, 340).R, 16, 25);
                    Assert.Null(atlas.Hierarchy.Find(map.Id)?.Bounds);
                }
                if (id == 1656)
                {
                    var painting = image.GetPixel(920, 660);
                    var parchment = image.GetPixel(320, 660);
                    Assert.True(painting.B > painting.R);
                    Assert.True(parchment.R > parchment.B + 50);
                    using var modelMinimap = RetailMapImage.MinimapBackground(atlas, map);
                    Assert.NotNull(modelMinimap);
                    Assert.Equal((1002, 668), (modelMinimap.Width, modelMinimap.Height));
                }
                if (id is 1659 or 1661)
                {
                    using var modelMinimap = RetailMapImage.MinimapBackground(atlas, map);
                    Assert.NotNull(modelMinimap);
                    Assert.Equal(image.Size, modelMinimap.Size);
                    var (x, y) = id == 1659 ? (448, 405) : (540, 305);
                    Assert.InRange(modelMinimap.GetPixel(x, y).R, 17, 25);
                    Assert.InRange(image.GetPixel(x, y).R, 45, 70);
                    var (entranceX, entranceY) = id == 1659 ? (496, 128) : (533, 79);
                    Assert.NotEqual(image.GetPixel(0, 0), image.GetPixel(entranceX, entranceY));
                }
                Assert.True(Enumerable.Range(1, 23).SelectMany(x => Enumerable.Range(1, 23)
                    .Select(y => image.GetPixel(x * image.Width / 24, y * image.Height / 24).ToArgb())).Distinct().Count() > 16);
            }
            const string scenarioName = "Ardenweald Covenant Chapter 2 Scenario";
            var scenario = Assert.Single(atlas.BrowseMaps, map => map.Name == scenarioName);
            Assert.Equal(1720, scenario.Id);
            Assert.Equal(1720, Assert.Single(Place.Find(Place.Maps(atlas.BrowseMaps, atlas), scenarioName)).MapId);
            Assert.DoesNotContain(scenario, atlas.World);
            Assert.Null(atlas.Hierarchy.Project(new(.3, .4), 1720, 1543));
            Assert.DoesNotContain(MapCatalog.For(RetailTests.State(false)), map => map.Name == scenarioName);
            var seaMaps = Place.Find(Place.Maps(atlas.BrowseMaps, atlas), "The Great Sea");
            Assert.Equal("Minimap overview", Assert.Single(seaMaps, place => place.MapId == 2668).Detail);
            Assert.Contains(seaMaps, place => place.MapId is 1156 or 1157 && place.Detail.Contains("Battle for Azeroth"));
            Assert.All(seaMaps, place => Assert.DoesNotContain($"Map {place.MapId}", place.Detail));
            using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
            Assert.Equal(new[] { 1978, 2057 }, atlas.Versions(1978).Select(version => version.MapId));
            Assert.Empty(atlas.Versions(2063));
            Assert.Null(RetailMapImage.MinimapBackground(atlas, scenario));
            var unlinked = atlas.Maps.Single(m => (m.Instance?.UiMapId ?? m.Id) == 1762);
            using var fallback = RetailMapImage.Create(unlinked, root.FullName, out var fallbackBuild, out var fallbackMinimap);
            Assert.NotNull(fallback);
            Assert.Null(fallbackBuild);
            Assert.False(fallbackMinimap);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void LegacyTorghastFloorWithConflictingFramesDisplaysOnlyVerifiedDetails()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.BrowseMaps, map => (map.Instance?.UiMapId ?? map.Id) == 1615);
        Assert.Null(RetailMapImage.IndexedBackground(atlas, map));
        Assert.Null(RetailMapImage.MinimapBackground(atlas, map));
        var details = RetailMapImage.ModelDetails(state, map);
        Assert.Equal(new int?[] { 48177, 48178, 48180 }, details.Select(detail => detail.AssignmentId));
        Assert.Empty(RetailMapImage.ModelDetails(RetailTests.State(false), map));
        Assert.Empty(RetailMapImage.ModelDetails(state, map with { SourceUrl = "" }));
        using var display = RetailMapImage.ModelDetailOverview(state, map);
        Assert.NotNull(display);
        Assert.Equal((1096, 1096), (display.Width, display.Height));
        var frames = RetailMapImage.ModelDetails(state, map, positioned: true);
        Assert.Equal(new int?[] { 48177, 48184, 48188 }, frames.Select(frame => frame.AssignmentId));
        Assert.Null(frames[2].ModelGroupId);
        Assert.Empty(RetailMapImage.ModelDetails(RetailTests.State(false), map, positioned: true));
        Assert.Empty(RetailMapImage.ModelDetails(state, map with { SourceUrl = "" }, positioned: true));
        foreach (var frame in frames)
        {
            using var picture = RetailMapImage.ModelDetail(state, map, frame, positioned: true);
            Assert.NotNull(picture);
            Assert.Equal((1002, 668), (picture.Width, picture.Height));
        }
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Empty(RetailMapImage.ModelDetails(state, map, positioned: true));
    }

    [Fact]
    public void PairedTorghastVersionsExposeBothOriginalMapsOnlyForTheReviewedClient()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var maps = atlas.BrowseMaps.ToDictionary(map => map.Id);
        using var pack = GameFiles.Open("Retail.phase-art.zip");
        Assert.NotNull(pack);
        using var archive = new System.IO.Compression.ZipArchive(pack);
        using var entry = archive.GetEntry("torghast-pairs.json")!.Open();
        using var receipt = System.Text.Json.JsonDocument.Parse(entry);
        var pairs = receipt.RootElement.GetProperty("pairs").EnumerateArray().ToArray();
        Assert.Equal(82, pairs.Length);
        foreach (var pair in pairs)
        {
            var minimap = pair.GetProperty("minimapMapId").GetInt32();
            var illustrated = pair.GetProperty("illustrationMapId").GetInt32();
            var expected = new[] { new RetailAtlas.MapVersion(minimap, "Client minimap"),
                new RetailAtlas.MapVersion(illustrated, "Illustrated floor") };
            Assert.Equal(expected, RetailMapImage.RelatedIllustratedVersions(state, maps[minimap]));
            Assert.Equal(expected, RetailMapImage.RelatedIllustratedVersions(state, maps[illustrated]));
            Assert.Equal(minimap, atlas.GeographicMapId(minimap));
            Assert.Equal(minimap, atlas.GeographicMapId(illustrated));
            Assert.Empty(atlas.Versions(minimap));
            Assert.Empty(atlas.Versions(illustrated));
        }
        // These layouts share filename families but have different model assignments.
        Assert.Empty(RetailMapImage.RelatedIllustratedVersions(state, maps[1716]));
        Assert.Empty(RetailMapImage.RelatedIllustratedVersions(state, maps[1843]));
        Assert.Null(atlas.RelatedTorghastFloor(1716));
        Assert.Null(atlas.RelatedTorghastFloor(1843));
        Assert.Equal(1624, RetailMapImage.PreferredGeographicMap(state, maps[1836]));
        Assert.Equal(1624, RetailMapImage.PreferredGeographicMap(state, maps[1624]));
        Assert.Equal(1843, RetailMapImage.PreferredGeographicMap(state, maps[1843]));
        Assert.Equal(1836, RetailMapImage.PreferredGeographicMap(RetailTests.State(false), maps[1836]));
        using (new GameFilesTests.IsolatedCache(keepBaseline: true))
            Assert.Equal(1836, RetailMapImage.PreferredGeographicMap(state, maps[1836]));
        Assert.Empty(RetailMapImage.RelatedIllustratedVersions(RetailTests.State(false), maps[1836]));
        Assert.Empty(RetailMapImage.RelatedIllustratedVersions(state, maps[1836] with { SourceUrl = "" }));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Empty(RetailMapImage.RelatedIllustratedVersions(state, maps[1836]));
        Assert.Equal(1836, RetailMapImage.PreferredGeographicMap(state, maps[1836]));
    }

    [Theory]
    [InlineData(1616, 710, 455)]
    [InlineData(1617, 687, 435)]
    public void ArchivedTorghastIllustrationUsesItsOwnMapAndFrame(int id, int x, int y)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.BrowseMaps, map => map.Id == id);
        Assert.False(atlas.FlightArt.ContainsKey(id));
        using var image = RetailMapImage.IndexedBackground(atlas, map);
        Assert.NotNull(image);
        Assert.Equal((1920, 1280), (image.Width, image.Height));
        var centre = image.GetPixel(x, y);
        Assert.True(centre.B > centre.R + 20);
        Assert.Null(RetailMapImage.IndexedBackground(atlas, map with { SourceUrl = "" }));
        Assert.False(RetailMapImage.HasIllustrationMinimapVersion(state, map));
        Assert.DoesNotContain(MapCatalog.For(RetailTests.State(false)), candidate => candidate.Name == map.Name);
    }

    [Fact]
    public void DarkCitadelMinimapDetailsStaySeparateFromTheFloorAndOtherClients()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var citadel = Assert.Single(atlas.Floors, map => map.Instance?.UiMapId == 1611);
        var lower = Assert.Single(atlas.Floors, map => map.Instance?.UiMapId == 1610);
        var details = RetailMapImage.ModelDetails(state, citadel);
        Assert.Equal(new int?[] { 48083, 48084 }, details.Select(detail => detail.AssignmentId));
        Assert.Equal(new int?[] { 61801, 61807 }, details.Select(detail => detail.ModelGroupId));
        var positioned = Assert.Single(RetailMapImage.ModelDetails(state, citadel, positioned: true));
        Assert.Equal(61801, positioned.ModelGroupId);
        using var frame = RetailMapImage.ModelDetail(state, citadel, positioned, positioned: true);
        Assert.NotNull(frame);
        Assert.Equal((1002, 668), (frame.Width, frame.Height));
        Assert.True(Enumerable.Range(1, 7).SelectMany(x => Enumerable.Range(1, 7)
            .Select(y => frame.GetPixel(434 + x * 24, 450 + y * 22).ToArgb())).Distinct().Count() > 16);
        Assert.True(Enumerable.Range(1, 7).SelectMany(x => Enumerable.Range(1, 7)
            .Select(y => frame.GetPixel(524 + x * 24, 145 + y * 24).ToArgb())).Distinct().Count() > 16);
        Assert.Null(RetailMapImage.ModelDetail(state, lower, positioned, positioned: true));
        Assert.Null(RetailMapImage.ModelDetail(RetailTests.State(false), citadel, positioned, positioned: true));
        Assert.Null(RetailMapImage.ModelDetail(state, citadel, details[1], positioned: true));
        Assert.Null(RetailMapImage.MinimapBackground(atlas, citadel));
        using var illustration = RetailMapImage.IndexedBackground(atlas, citadel);
        Assert.NotNull(illustration);
        Assert.Equal((1002, 668), (illustration.Width, illustration.Height));
        Assert.NotEqual(frame.GetPixel(559, 350), illustration.GetPixel(559, 350));
        Assert.Null(RetailMapImage.IndexedBackground(atlas, citadel with { SourceUrl = "" }));
        using var overview = RetailMapImage.ModelDetailOverview(state, citadel);
        Assert.NotNull(overview);
        Assert.Equal((1096, 560), (overview.Width, overview.Height));
        Assert.Null(RetailMapImage.ModelDetailOverview(state, lower));
        Assert.Empty(RetailMapImage.ModelDetails(state, lower));
        Assert.Empty(RetailMapImage.ModelDetails(state, citadel with { SourceUrl = "" }));
        foreach (var detail in details)
        {
            Assert.Equal(2236, detail.GameMapId);
            Assert.Equal(27720521, detail.ModelPlacementId);
            Assert.Null(RetailMapImage.ModelDetail(state, lower, detail));
            Assert.Null(RetailMapImage.ModelDetail(state, citadel, detail with { ModelGroupId = 61797 }));
            Assert.Null(RetailMapImage.ModelDetail(RetailTests.State(false), citadel, detail));
            using var image = RetailMapImage.ModelDetail(state, citadel, detail);
            Assert.NotNull(image);
            Assert.Equal((512, 512), (image.Width, image.Height));
            Assert.True(Enumerable.Range(1, 15).SelectMany(x => Enumerable.Range(1, 15)
                .Select(y => image.GetPixel(x * 32, y * 32).ToArgb())).Distinct().Count() > 16);
            var column = detail.AssignmentId == details[0].AssignmentId ? 0 : 1;
            Assert.Equal(image.GetPixel(256, 256), overview.GetPixel(280 + column * 536, 280));
        }
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Empty(RetailMapImage.ModelDetails(state, citadel));
        Assert.Null(RetailMapImage.ModelDetailOverview(state, citadel));
        Assert.Null(RetailMapImage.ModelDetail(state, citadel, positioned, positioned: true));
        Assert.Null(RetailMapImage.ModelDetail(state, citadel, details[0]));
        state.Sections["client"].Data!["build"] = "71586";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Empty(RetailMapImage.ModelDetails(state, citadel));
    }

    [Fact]
    public void RetailDarkshoreFinalPhaseUsesItsOwnUnpositionedTerrain()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var standard = atlas.Maps.Single(map => map.Id == 62);
        var adventure = atlas.Maps.Single(map => map.Id == 1309);
        var phase = atlas.Maps.Single(map => map.Id == 1343);
        var detail = Assert.Single(RetailMapImage.TerrainDetails(state, standard));
        Assert.False(detail.Positioned);
        Assert.Equal(1343, detail.RelatedUiMapId);
        Assert.Equal(10288, detail.AreaId);
        Assert.Equal((2131, 2393025), (detail.Source.GameMapId, detail.Source.WdtFileId));
        Assert.Null(detail.Source.AssignmentId);
        Assert.Equal(standard.Id, atlas.GeographicMapId(phase.Id));
        Assert.Equal(atlas.Versions(standard.Id), atlas.Versions(phase.Id));
        Assert.Contains(atlas.Versions(standard.Id), version => version.MapId == phase.Id);
        Assert.DoesNotContain(atlas.LocationReferenceLinks, link => link.MapId == phase.Id);
        Assert.False(atlas.FlightArt.ContainsKey(phase.Id));

        using var terrain = RetailMapImage.UnpositionedTerrainOverview(state, phase);
        using var phasePreview = RetailMapImage.TerrainDetailBackground(state, standard, detail);
        using var standardArt = RetailMapImage.IndexedBackground(atlas, standard);
        Assert.NotNull(terrain);
        Assert.NotNull(phasePreview);
        Assert.NotNull(standardArt);
        Assert.Equal((668, 1002), (terrain.Width, terrain.Height));
        Assert.Equal(terrain.Size, phasePreview.Size);
        Assert.Equal(terrain.GetPixel(410, 675), phasePreview.GetPixel(410, 675));
        var colours = from x in Enumerable.Range(1, 23)
                      from y in Enumerable.Range(1, 23)
                      select terrain.GetPixel(x * terrain.Width / 24, y * terrain.Height / 24).ToArgb();
        Assert.True(colours.Distinct().Count() > 64);
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, standard));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, adventure, detail));
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, phase with { SourceUrl = "" }));
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(RetailTests.State(false), phase));

        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, phase));
        state.Sections["client"].Data!["build"] = "71586";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Empty(RetailMapImage.TerrainDetails(state, standard));
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, phase));
    }

    [Theory]
    [InlineData(2026)]
    [InlineData(2107)]
    public void RetailArchivedForbiddenReachUsesItsHistoricallyLinkedIllustration(int id)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.Maps, map => map.Id == id);
        var donor = Assert.Single(atlas.Maps, map => map.Id == 2118);
        var (picture, sourceBuild) = RetailMapImage.ArchivedWorldArtwork(state, map)
            ?? throw new InvalidDataException("Missing archived Forbidden Reach artwork.");
        using var image = picture;
        Assert.Equal("10.0.2.46479", sourceBuild);
        Assert.Equal((1920, 1280), (image.Width, image.Height));
        Assert.Null(atlas.Artwork(id));
        Assert.Null(atlas.Hierarchy.Find(id)?.Bounds);
        Assert.Equal(2118, atlas.GeographicMapId(id));
        Assert.Equal(atlas.Versions(donor.Id), atlas.Versions(id));
        Assert.Contains(atlas.Versions(donor.Id), version => version.MapId == id &&
            version.Label.StartsWith($"Archived illustration · {sourceBuild} · View ", StringComparison.Ordinal));
        Assert.Null(atlas.ProjectAdviceLocation(state,
            new MapPoi("archive", id, "Historical point", "Landmark", .3, .4, "Fixture"), donor.Id));
        using var original = RetailMapImage.Create(donor, Path.GetTempPath(), out var build);
        Assert.Equal(atlas.Build, build);
        Assert.NotNull(original);
        Assert.Equal(image.Size, original.Size);
        foreach (var (x, y) in new[] { (210, 382), (850, 725), (1600, 445) })
            Assert.Equal(original.GetPixel(x, y), image.GetPixel(x, y));
        Assert.Null(RetailMapImage.ArchivedWorldArtwork(state, donor));
        Assert.Null(RetailMapImage.ArchivedWorldArtwork(state, map with { SourceUrl = "" }));
        Assert.Null(RetailMapImage.ArchivedWorldArtwork(RetailTests.State(false), map));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.ArchivedWorldArtwork(state, map));
        state.Sections["client"].Data!["build"] = "71586";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Null(RetailMapImage.ArchivedWorldArtwork(state, map));
    }

    [Fact]
    public void RetailSolesaTerrainUsesItsOwnWorldWithoutAnAuthoredFrame()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.Maps, map => map.Id == 1523);
        var other = Assert.Single(atlas.Maps, map => map.Id == 1343);
        var detail = Assert.Single(RetailMapImage.TerrainDetails(state, map));
        Assert.False(detail.Positioned);
        Assert.Equal((1523, (int?)1523, 10887), (detail.ParentMapId, detail.RelatedUiMapId, detail.AreaId));
        Assert.Equal((2246, 2994815), (detail.Source.GameMapId, detail.Source.WdtFileId));
        Assert.Null(detail.Source.AssignmentId);
        Assert.Null(atlas.Hierarchy.Find(map.Id)?.Bounds);
        Assert.Empty(atlas.Versions(map.Id));
        using var terrain = RetailMapImage.UnpositionedTerrainOverview(state, map);
        Assert.NotNull(terrain);
        Assert.Equal((512, 512), (terrain.Width, terrain.Height));
        Assert.True(Enumerable.Range(1, 15).SelectMany(x => Enumerable.Range(1, 15)
            .Select(y => terrain.GetPixel(x * 32, y * 32).ToArgb())).Distinct().Count() > 64);
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, other, detail));
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(RetailTests.State(false), map));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, map));
        state.Sections["client"].Data!["build"] = "71586";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, map));
    }

    [Theory]
    [InlineData(8044, "Tyr's Fall · Artifact scenario", 768, 768)]
    [InlineData(7978, "Tomb of Tyr · Interior", 1002, 668)]
    public void RetailTirisfalArtifactDetailsUseTheirOwnWorld(int areaId, string name, int width, int height)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var parent = atlas.Maps.Single(map => map.Id == 18);
        var legacy = atlas.Maps.Single(map => map.Id == 997);
        var preview = Assert.Single(RetailMapImage.TerrainDetails(state, parent), item => item.AreaId == areaId);
        Assert.Equal(name, preview.Name);
        Assert.False(preview.Positioned);
        Assert.Null(preview.RelatedUiMapId);
        Assert.Null(preview.Source.AssignmentId);
        Assert.Equal((1539, 1281459), (preview.Source.GameMapId, preview.Source.WdtFileId));
        using var terrain = RetailMapImage.TerrainDetailBackground(state, parent, preview);
        Assert.NotNull(terrain);
        Assert.Equal((width, height), (terrain.Width, terrain.Height));
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, parent));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, legacy, preview));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), parent, preview));
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, parent, preview));
    }

    [Theory]
    [InlineData(76, 1256, "The Ruined Reaches", 39829, 1, 782779)]
    [InlineData(108, 3978, "Lower Veil Shil'ak", 39880, 530, 828395)]
    [InlineData(194, 4770, "First Bank of Kezan", 40510, 648, 787837)]
    public void RetailLegacyExplorationDetailsUseNativeTerrainOnTheExactZone(
        int parentId, int areaId, string name, int assignment, int world, int wdt)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var parent = atlas.Maps.Single(map => map.Id == parentId);
        var unrelated = atlas.Maps.Single(map => map.Id == 14);
        var detail = Assert.Single(RetailMapImage.TerrainDetails(state, parent), item => item.AreaId == areaId);
        Assert.Equal(name, detail.Name);
        Assert.Equal((assignment, world, wdt), (detail.Source.AssignmentId, detail.Source.GameMapId, detail.Source.WdtFileId));
        Assert.Null(detail.RelatedUiMapId);
        Assert.True(detail.Positioned);
        using var image = RetailMapImage.TerrainDetailBackground(state, parent, detail);
        Assert.NotNull(image);
        Assert.Equal((1002, 668), (image.Width, image.Height));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, unrelated, detail));
        if (parentId == 76)
        {
            var alternate = atlas.Maps.Single(map => map.Id == 1317);
            Assert.Contains(detail, RetailMapImage.TerrainDetails(state, alternate));
            using var alternatePreview = RetailMapImage.TerrainDetailBackground(state, alternate, detail);
            Assert.NotNull(alternatePreview);
        }
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), parent, detail));
    }

    [Theory]
    [InlineData(16777, "Cloudlight Beacon")]
    [InlineData(16787, "The Forum")]
    [InlineData(16789, "The Fangs")]
    [InlineData(16897, "Diver's Arch")]
    public void CoiledIsleTerrainDetailsUseTheirExactRetailZone(int areaId, string name)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var isle = atlas.Maps.Single(map => map.Id == 2512);
        var parent = atlas.Maps.Single(map => map.Id == 2537);
        var detail = Assert.Single(RetailMapImage.TerrainDetails(state, isle), candidate => candidate.AreaId == areaId);
        Assert.Equal(name, detail.Name);
        Assert.Equal((69193, 0, 775971), (detail.Source.AssignmentId, detail.Source.GameMapId, detail.Source.WdtFileId));
        Assert.Null(detail.RelatedUiMapId);
        Assert.True(detail.Positioned);
        using var image = RetailMapImage.TerrainDetailBackground(state, isle, detail);
        Assert.NotNull(image);
        Assert.Equal((1002, 668), (image.Width, image.Height));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, parent, detail));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), isle, detail));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, isle, detail));
    }

    [Fact]
    public void RetailArenaArtworkOpensOnlyFromItsExactGeographicMap()
    {
        (int World, int Area, int Parent)[] venues =
        [
            (572, 3968, 18), (617, 4378, 126), (980, 6296, 249), (1134, 6732, 379),
            (1504, 7816, 641), (1505, 7822, 107), (1552, 8008, 641), (1672, 8482, 105),
            (1825, 9279, 1161), (1911, 9992, 862), (2167, 10497, 1462), (2373, 13428, 1533),
            (2509, 13972, 1536), (2547, 14083, 1970), (2563, 14436, 2023), (2759, 15332, 2346)
        ];
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var forever = RetailTests.State(false);
        var creche = atlas.Maps.Single(map => (map.Instance?.UiMapId ?? map.Id) == 2373);
        foreach (var (world, area, parentId) in venues)
        {
            var parent = atlas.Maps.Single(map => map.Id == parentId);
            var preview = Assert.Single(RetailMapImage.TerrainDetails(state, parent), item => item.AreaId == area);
            Assert.EndsWith(" · PvP arena", preview.Name);
            Assert.False(preview.Positioned);
            Assert.Null(preview.RelatedUiMapId);
            Assert.Null(preview.Source.AssignmentId);
            Assert.Equal(world, preview.Source.GameMapId);
            Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, parent));
            Assert.Null(RetailMapImage.TerrainDetailBackground(state, creche, preview));
            Assert.Null(RetailMapImage.TerrainDetailBackground(forever, parent, preview));
            using var artwork = RetailMapImage.TerrainDetailBackground(state, parent, preview);
            Assert.NotNull(artwork);
            Assert.InRange(artwork.Width, 256, 1002);
            Assert.InRange(artwork.Height, 256, 1002);
        }

        var undermine = atlas.Maps.Single(map => map.Id == 2346);
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Empty(RetailMapImage.TerrainDetails(state, undermine));
        state.Sections["client"].Data!["build"] = "71586";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Empty(RetailMapImage.TerrainDetails(state, undermine));
    }


    [Theory]
    [InlineData(2214, 2710, 15133, "Awakening the Machine", 1002, 363)]
    [InlineData(2216, 2713, 15134, "Escape the Burrows!", 1002, 1002)]
    [InlineData(2351, 3081, 16989, "Cursed Keepsake", 835, 1002)]
    [InlineData(2352, 3081, 16989, "Cursed Keepsake", 835, 1002)]
    public void RetailScenarioTerrainOpensOnItsSourcedGeographicMaps(int parent, int world, int area, string name, int width, int height)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = atlas.Maps.Single(candidate => candidate.Id == parent);
        var unrelated = atlas.Maps.Single(candidate => candidate.Id == 18);
        var preview = Assert.Single(RetailMapImage.TerrainDetails(state, map), detail => detail.AreaId == area);
        Assert.Equal($"{name} · Scenario", preview.Name);
        Assert.Equal(world, preview.Source.GameMapId);
        Assert.Null(preview.RelatedUiMapId);
        Assert.Null(preview.Source.AssignmentId);
        Assert.False(preview.Positioned);
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, map));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, unrelated, preview));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), map, preview));
        using var picture = RetailMapImage.TerrainDetailBackground(state, map, preview);
        Assert.NotNull(picture);
        Assert.Equal((width, height), (picture.Width, picture.Height));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, map, preview));
        state.Sections["client"].Data!["build"] = "71586";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Empty(RetailMapImage.TerrainDetails(state, map));
    }


    [Theory]
    [InlineData(84, 1620, 8234, "The Unseen Blade · Artifact scenario", 1002, 723)]
    [InlineData(23, 1611, 8346, "Light's Hope Chapel · Class campaign", 1002, 501)]
    [InlineData(2022, 2534, 14007, "Obsidian Citadel · Campaign", 1002, 1002)]
    [InlineData(192, 2819, 4896, "The Frozen Throne · Arthas Lorewalking", 1002, 533)]
    [InlineData(862, 3060, 16917, "Battle for Dazar'alor · Jaina Lorewalking", 851, 1002)]
    [InlineData(14, 1945, 9734, "Battle for Azeroth · Outdoor phase", 1002, 835)]
    [InlineData(1527, 2241, 10833, "Visions of N'Zoth · Outdoor phase", 1002, 802)]
    [InlineData(249, 2241, 10833, "Visions of N'Zoth · Outdoor phase", 1002, 802)]
    [InlineData(525, 1203, 6960, "The Battle of Thunder Pass", 1002, 1002)]
    [InlineData(539, 1277, 7083, "Karabor · Defense and vision", 1002, 752)]
    [InlineData(550, 1329, 6755, "And Justice for Thrall · Grommashar", 1002, 1002)]
    [InlineData(543, 1402, 7415, "The Iron Approach", 501, 1002)]
    [InlineData(550, 1431, 7462, "Highmaul Coliseum", 832, 1002)]
    [InlineData(572, 1455, 7519, "Edge of Reality", 1002, 370)]
    [InlineData(680, 1612, 8259, "Fangs of Ashamane · Falanaar exterior", 1002, 1002)]
    [InlineData(680, 1626, 8390, "Withered Army Training · Falanaar exterior", 668, 1002)]
    [InlineData(680, 1662, 7637, "Siege of Suramar · City exterior", 1002, 752)]
    [InlineData(680, 1812, 9207, "Nightborne · Starting area", 1002, 1002)]
    [InlineData(198, 1730, 8653, "Defense of Aviana · Shrine of Aviana", 1002, 501)]
    [InlineData(630, 1731, 8663, "You Can't Take the Sky from Me · Rhut'van Peak", 1002, 1002)]
    [InlineData(641, 1478, 7708, "The Fate of Val'sharah · Temple of Elune", 1002, 501)]
    [InlineData(630, 1616, 8207, "The Mage Hunter · Faronaar and Balaadur's realm", 1002, 530)]
    [InlineData(90, 1617, 8250, "Rescue Koltira · Interior map", 1002, 690)]
    [InlineData(646, 1695, 7543, "Legion Command Ship · Interior details", 1002, 460)]
    [InlineData(858, 1695, 7543, "Legion Command Ship · Interior details", 1002, 460)]
    [InlineData(646, 1698, 8538, "The Highlord's Return · Twisting Nether", 1002, 923)]
    [InlineData(754, 1710, 8583, "End of the Risen Threat · Exterior", 1002, 800)]
    [InlineData(754, 1710, 8583, "End of the Risen Threat · The Rook's Roost (model detail)", 1002, 668, null, 48368, 16932868)]
    [InlineData(349, 1744, 8712, "Trial of Style · Assembly Chamber", 1002, 918)]
    [InlineData(1533, 2305, 13229, "The Greater Good · Citadel of Loyalty and Elysian Hold", 1002, 429)]
    [InlineData(717, 1684, 8561, "Thwarting the Twins · Twisting Nether", 935, 1002)]
    [InlineData(717, 1719, 8644, "The Wrathsteed of Xoroth · Summoning Platform", 935, 1002)]
    [InlineData(705, 1703, 8645, "The God-Queen's Fury · Hall of Glory", 1002, 946)]
    [InlineData(141, 1673, 8483, "Closing the Eye · Platform", 894, 1002)]
    [InlineData(141, 2223, 10526, "Essence of Eternity", 891, 1002)]
    [InlineData(734, 1737, 8709, "Akazamzarak's Hat · Pocket dimension", 1002, 932)]
    [InlineData(379, 1014, 6153, "Serenity's End · Peak of Serenity", 1002, 925)]
    [InlineData(371, 971, 5853, "Garrosh'ar Point · Alliance landing", 1002, 1002)]
    [InlineData(371, 972, 5876, "Serpent's Heart · Before the battle", 1002, 1002)]
    [InlineData(371, 1076, 6523, "Honeydew Glade · Horde landing", 1002, 1002)]
    [InlineData(65, 731, 4944, "Thal'darah Grove · After the bombardment", 1002, 1002)]
    [InlineData(1, 1074, 6529, "Hellscream's Fist · Departure for Pandaria", 891, 1002)]
    [InlineData(504, 1120, 6725, "Sunreaver Onslaught · Fleet and landing", 1002, 530)]
    [InlineData(504, 1121, 6724, "Kirin Tor Offensive · Fleet and landing", 1002, 530)]
    [InlineData(504, 1126, 6677, "Isle of Thunder · Campaign terrain", 992, 1002)]
    [InlineData(516, 1126, 6677, "Isle of Thunder · Campaign terrain", 992, 1002)]
    [InlineData(42, 1533, 7971, "Karazhan Catacombs · Artifact halls", 1002, 668)]
    [InlineData(46, 1533, 7971, "Karazhan Catacombs · Artifact halls", 1002, 668)]
    [InlineData(115, 930, 9463, "A Dark Place · Uuna", 688, 1002)]
    [InlineData(379, 1526, 8451, "The Voice of Thunder · Temple of the White Tiger", 668, 1002)]
    [InlineData(593, 1374, 7381, "The Trial of Faith · Auchindoun", 1002, 668)]
    [InlineData(535, 1374, 7381, "The Trial of Faith · Auchindoun", 1002, 668)]
    [InlineData(567, 1884, 10047, "Echo of Garrosh Hellscream · Inner Sanctum", 1002, 668)]
    [InlineData(85, 1884, 10047, "Echo of Garrosh Hellscream · Inner Sanctum", 1002, 668)]
    [InlineData(22, 2465, 13650, "Andorhal · Uther's memory", 1002, 501)]
    [InlineData(1533, 2465, 13650, "Andorhal · Uther's memory", 1002, 501)]
    [InlineData(1912, 2471, 13664, "The Primus Returns · Campaign chamber", 1002, 1002)]
    [InlineData(2300, 2687, 15175, "The Sinkhole · Flooded cavern", 970, 1002)]
    [InlineData(2300, 2767, 15006, "The Sinkhole · Dry cavern", 1002, 670)]
    [InlineData(2259, 2689, 15008, "Tak-Rethan Abyss · Flooded cavern", 417, 1002)]
    [InlineData(2259, 2768, 15327, "Tak-Rethan Abyss · Dry cavern", 501, 1002)]
    [InlineData(2269, 2836, 16075, "Earthcrawl Mines · Brann's story", 655, 1002)]
    [InlineData(2125, 2950, 16551, "Story Mode · Raszageth's arena", 1002, 877)]
    [InlineData(42, 0, 8420, "Forgotten Crypt", 1002, 668, 39586)]
    [InlineData(517, 1126, 6681, "Lightning Vein Mine · Interior", 1002, 668, null, null, 8513458)]
    [InlineData(379, 1764, 8980, "Endless Halls · Room scenery", 1002, 1002)]
    [InlineData(379, 870, 6200, "Tomb of Secrets · Interior", 1002, 668, 42228, null, 6731242)]
    [InlineData(1705, 2162, 10472, "Torghast Entrance · Expanded corridor view", 1002, 668)]
    [InlineData(1911, 2162, 10472, "Torghast Entrance · Expanded corridor view", 1002, 668)]
    [InlineData(1658, 2162, 10472, "Torghast · Legacy floor fragment", 1002, 668, 50137, 61885, 29171388)]
    [InlineData(1536, 2222, 11462, "Etheric Vault · Interior", 1002, 668, 47601, 62200, 26343933)]
    public void RetailPhaseArtworkKeepsItsGeographicMap(int parent, int world, int area, string name, int width, int height,
        int? assignment = null, int? modelGroup = null, int? modelPlacement = null)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = atlas.Maps.Single(candidate => (candidate.Instance?.UiMapId ?? candidate.Id) == parent);
        var darkCitadel = atlas.Maps.Single(candidate => candidate.Instance?.UiMapId == 1611);
        var preview = Assert.Single(RetailMapImage.TerrainDetails(state, map),
            detail => detail.AreaId == area && detail.Source.ModelGroupId == modelGroup);
        Assert.Equal(name, preview.Name);
        Assert.Equal(world, preview.Source.GameMapId);
        Assert.Null(preview.RelatedUiMapId);
        Assert.Equal(assignment, preview.Source.AssignmentId);
        Assert.Equal(modelPlacement, preview.Source.ModelPlacementId);
        Assert.False(preview.Positioned);
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, map));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, darkCitadel, preview));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), map, preview));
        using var picture = RetailMapImage.TerrainDetailBackground(state, map, preview);
        Assert.NotNull(picture);
        Assert.Equal((width, height), (picture.Width, picture.Height));
        using var fallback = RetailMapImage.TerrainFallbackFragment(state, map);
        if (parent == 1658)
        {
            Assert.NotNull(fallback);
            Assert.Equal(picture.Size, fallback.Size);
            Assert.Null(RetailMapImage.TerrainFallbackFragment(RetailTests.State(false), map));
            state.Sections["client"].Data!["build"] = "71585";
            Assert.Null(RetailMapImage.TerrainFallbackFragment(state, map));
        }
        else
            Assert.Null(fallback);
    }

    [Theory]
    [InlineData(1490016533, "Quillgrave", null, 768, 768)]
    [InlineData(1490016621, "Red Hollow", RetailAtlas.TaleboundHubMapId, 576, 768)]
    [InlineData(1490016402, "Darkhaven", RetailAtlas.TaleboundHubMapId, 1002, 859)]
    [InlineData(1490016391, "Greenthistle Wood", RetailAtlas.TaleboundHubMapId, 877, 1002)]
    [InlineData(1490016409, "Greywake's Expedition", RetailAtlas.TaleboundHubMapId, 1002, 911)]
    [InlineData(1490016387, "Grove of the Night Court", RetailAtlas.TaleboundHubMapId, 877, 1002)]
    [InlineData(RetailAtlas.TaleboundFinaleMapId, "Quillgrave", RetailAtlas.TaleboundHubMapId, 1002, 1002)]
    public void TaleboundTerrainOpensOnlyInTheMatchingRetailBuild(int id, string name, int? parent, int width, int height)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(MapCatalog.For(state), map => map.Id == id);
        Assert.Equal(name, map.Name);
        Assert.Empty(map.Points);
        var link = Assert.IsType<MapLink>(atlas.Hierarchy.Find(id));
        Assert.Equal(parent, link.ParentMapId);
        Assert.Null(link.Bounds);
        Assert.Null(atlas.Hierarchy.Project(new(.5, .5), id, 947));
        Assert.DoesNotContain(atlas.World, item => item.Id == id);
        using var image = RetailMapImage.UnpositionedTerrainOverview(state, map);
        Assert.NotNull(image);
        Assert.Equal((width, height), (image.Width, image.Height));
        Assert.Empty(RetailMapImage.TerrainDetails(state, map));

        var forever = RetailTests.State(false);
        Assert.DoesNotContain(MapCatalog.For(forever), item => item.Id == id);
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(forever, map));
        state.Sections["client"].Data!["build"] = "71585";
        Assert.DoesNotContain(MapCatalog.For(state), item => item.Id == id);
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, map));
    }


    [Fact]
    public void TaleboundFinaleIsAnExactVersionOfQuillgrave()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var hub = RetailAtlas.TaleboundHubMapId;
        var finale = RetailAtlas.TaleboundFinaleMapId;
        Assert.Equal(hub, atlas.GeographicMapId(finale));
        Assert.Collection(atlas.Versions(hub),
            choice => Assert.Equal(new RetailAtlas.MapVersion(hub, "Quillgrave"), choice),
            choice => Assert.Equal(new RetailAtlas.MapVersion(finale, "The Final Confrontation"), choice));
        Assert.Equal(atlas.Versions(hub), atlas.Versions(finale));

        state.Sections["client"].Data!["build"] = "71585";
        Assert.DoesNotContain(MapCatalog.For(state), map => map.Id == hub || map.Id == finale);
    }

    [Fact]
    public void RetailPillarNestXeshShowsTheLowerChamberOnItsOwnCityMap()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var city = Assert.Single(atlas.Maps, map => map.Id == 2216);
        var azjKahet = Assert.Single(atlas.Maps, map => map.Id == 2255);
        var underground = Assert.Single(atlas.BrowseMaps, map => map.Id == 2275);
        var cave = Assert.Single(RetailMapImage.TerrainDetails(state, city), detail => detail.AreaId == 14948);
        Assert.Equal("Pillar-nest Xesh · Interior", cave.Name);
        Assert.Equal((70335, 43938138), (cave.Source.ModelGroupId!.Value, cave.Source.ModelPlacementId!.Value));
        Assert.False(cave.Positioned);
        Assert.Contains(cave, RetailMapImage.TerrainDetails(state, underground));
        Assert.DoesNotContain(RetailMapImage.TerrainDetails(state, azjKahet), detail => detail.AreaId == 14948);
        Assert.DoesNotContain(RetailMapImage.TerrainDetails(state, city), detail => detail.AreaId == 14946);
        using var artwork = RetailMapImage.TerrainDetailBackground(state, city, cave);
        Assert.NotNull(artwork);
        Assert.Equal((1002, 568), (artwork.Width, artwork.Height));
        Assert.True(artwork.GetPixel(740, 280).B > artwork.GetPixel(740, 280).R);
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), city, cave));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, city, cave));
    }

    [Fact]
    public void RetailUndergroundQuestMapOpensItsTerrainAndPillarNestVosh()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var khazAlgar = Assert.Single(atlas.Maps, map => map.Id == 2274);
        var underground = Assert.Single(atlas.BrowseMaps, map => map.Id == 2275);
        var azjKahet = Assert.Single(atlas.Maps, map => map.Id == 2255);
        Assert.Equal(khazAlgar.Id, atlas.GeographicMapId(underground.Id));
        Assert.Contains(new RetailAtlas.MapVersion(underground.Id, "Underground · Client terrain"),
            atlas.Versions(khazAlgar.Id));
        Assert.Equal(atlas.Versions(khazAlgar.Id), atlas.Versions(underground.Id));
        Assert.Null(atlas.Hierarchy.Find(underground.Id)?.Bounds);
        Assert.Null(atlas.Hierarchy.Project(new(.57, .2), underground.Id, azjKahet.Id));

        using var terrain = RetailMapImage.UnpositionedTerrainOverview(state, underground);
        using var original = RetailMapImage.IndexedBackground(atlas, khazAlgar);
        Assert.NotNull(terrain);
        Assert.NotNull(original);
        Assert.Equal((939, 1002), (terrain.Width, terrain.Height));
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, khazAlgar));

        var cave = Assert.Single(RetailMapImage.TerrainDetails(state, azjKahet), detail => detail.AreaId == 14946);
        Assert.Equal("Pillar-nest Vosh · Interior", cave.Name);
        Assert.Equal((2601, 4914790, 70335, 44247940), (cave.Source.GameMapId, cave.Source.WdtFileId,
            cave.Source.ModelGroupId!.Value, cave.Source.ModelPlacementId!.Value));
        Assert.False(cave.Positioned);
        Assert.Contains(cave, RetailMapImage.TerrainDetails(state, underground));
        Assert.DoesNotContain(cave, RetailMapImage.TerrainDetails(state, khazAlgar));
        using var interior = RetailMapImage.TerrainDetailBackground(state, underground, cave);
        Assert.NotNull(interior);
        Assert.Equal((1002, 568), (interior.Width, interior.Height));
        var pool = interior.GetPixel(740, 280);
        Assert.True(pool.G > pool.R && pool.B > pool.R);
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), azjKahet, cave));
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(RetailTests.State(false), underground));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, azjKahet, cave));
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, underground));
    }

    [Fact]
    public void ScarletHallsStoryShowsItsOwnTerrainAndExactQuestMap()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var athenaeum = Assert.Single(atlas.Floors, map => map.Instance?.UiMapId == 432);
        var story = Assert.Single(atlas.BrowseMaps, map => map.Id == 2438);
        Assert.Equal(athenaeum.Id, atlas.GeographicMapId(story.Id));
        Assert.Contains(new RetailAtlas.MapVersion(story.Id, "Arator · The Path of Light"), atlas.Versions(athenaeum.Id));
        Assert.Contains(atlas.LocationReferenceLinks, link => link.MapId == story.Id);
        Assert.Equal(444, atlas.BaseArtId(story.Id));
        var objective = new MapPoi("quest", story.Id, "Sourced quest objective", "Quest", .5, .5,
            "Fixture", "https://example.test/quest");
        Assert.Null(atlas.ProjectAdviceLocation(state, objective, athenaeum.Id));

        var detail = Assert.Single(RetailMapImage.TerrainDetails(state, story), item => item.AreaId == 16170);
        Assert.Equal((2857, 6374630), (detail.Source.GameMapId, detail.Source.WdtFileId));
        Assert.False(detail.Positioned);
        Assert.Null(detail.Source.AssignmentId);
        Assert.DoesNotContain(detail, RetailMapImage.TerrainDetails(state, athenaeum));
        using var terrain = RetailMapImage.TerrainDetailBackground(state, story, detail);
        using var illustration = RetailMapImage.IndexedBackground(atlas, story);
        Assert.NotNull(terrain);
        Assert.NotNull(illustration);
        Assert.Equal((320, 580), (terrain.Width, terrain.Height));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, athenaeum, detail));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), story, detail));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, story, detail));
    }

    [Fact]
    public void RetailHeadlessHorsemanArtworkBelongsToScarletMonastery()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var gardens = atlas.Maps.Single(map => map.Instance?.UiMapId == 436);
        var cloister = atlas.Maps.Single(map => map.Instance?.UiMapId == 435);
        var halls = atlas.Maps.Single(map => map.Instance?.UiMapId == 431);
        var preview = Assert.Single(RetailMapImage.TerrainDetails(state, gardens), detail => detail.AreaId == 14872);
        Assert.Equal("The Headless Horseman", preview.Name);
        Assert.Equal((2645, 5169538), (preview.Source.GameMapId, preview.Source.WdtFileId));
        Assert.False(preview.Positioned);
        Assert.Null(preview.RelatedUiMapId);
        Assert.Null(preview.Source.AssignmentId);
        Assert.Contains(preview, RetailMapImage.TerrainDetails(state, cloister));
        Assert.DoesNotContain(preview, RetailMapImage.TerrainDetails(state, halls));
        using var terrain = RetailMapImage.TerrainDetailBackground(state, gardens, preview);
        using var otherFloor = RetailMapImage.TerrainDetailBackground(state, cloister, preview);
        Assert.NotNull(terrain);
        Assert.NotNull(otherFloor);
        Assert.Equal((592, 880), (terrain.Width, terrain.Height));
        Assert.Equal(terrain.GetPixel(300, 500), otherFloor.GetPixel(300, 500));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, halls, preview));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), gardens, preview));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, gardens, preview));
    }

    [Fact]
    public void RetailDracthyrStartingTerrainKeepsTheForbiddenReachViewport()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var reach = atlas.Maps.Single(map => map.Id == 2118);
        var creche = atlas.Maps.Single(map => (map.Instance?.UiMapId ?? map.Id) == 2373);
        var preview = Assert.Single(RetailMapImage.TerrainDetails(state, reach), item => item.AreaId == 15509);
        Assert.False(preview.Positioned);
        Assert.Null(preview.RelatedUiMapId);
        Assert.Null(preview.Source.AssignmentId);
        Assert.Equal((2785, 5903065), (preview.Source.GameMapId, preview.Source.WdtFileId));
        using var terrain = RetailMapImage.TerrainDetailBackground(state, reach, preview);
        Assert.NotNull(terrain);
        Assert.Equal((1002, 877), (terrain.Width, terrain.Height));
        Assert.Null(RetailMapImage.UnpositionedTerrainOverview(state, reach));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, creche, preview));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), reach, preview));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, reach, preview));
        state.Sections["client"].Data!["build"] = "71586";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Empty(RetailMapImage.TerrainDetails(state, reach));
    }

    [Fact]
    public void RetailNazjatarTerrainDetailsKeepTheExteriorSeparateFromRaidFloors()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var nazjatar = atlas.Maps.Single(map => map.Id == 1355);
        var overview = atlas.Maps.Single(map => map.Instance?.UiMapId == 1515);
        var floor = atlas.Maps.Single(map => map.Instance?.UiMapId == 1514);
        var details = RetailMapImage.TerrainDetails(state, nazjatar);
        Assert.Equal(new[] { "Gate of the Queen", "The Royal Approach" }, details.Select(detail => detail.Name));
        var gate = details[0];
        Assert.Equal(10546, gate.AreaId);
        Assert.Equal(1718, gate.Source.GameMapId);
        Assert.Equal(45973, gate.Source.AssignmentId);
        Assert.Equal(gate, Assert.Single(RetailMapImage.TerrainDetails(state, overview)));
        Assert.Empty(RetailMapImage.TerrainDetails(state, floor));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, floor, gate));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, overview, details[1]));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), nazjatar, gate));

        using var publishedGate = RetailMapImage.TerrainDetailBackground(state, nazjatar, gate);
        using var raidPreview = RetailMapImage.TerrainDetailBackground(state, overview, gate);
        using var royalApproach = RetailMapImage.TerrainDetailBackground(state, nazjatar, details[1]);
        using var originalRaid = RetailMapImage.MinimapBackground(atlas, overview);
        Assert.NotNull(publishedGate);
        Assert.NotNull(raidPreview);
        Assert.NotNull(royalApproach);
        Assert.NotNull(originalRaid);
        Assert.Equal((1002, 668), (publishedGate.Width, publishedGate.Height));
        Assert.Equal(publishedGate.GetPixel(501, 334), raidPreview.GetPixel(501, 334));
        Assert.NotEqual(publishedGate.GetPixel(501, 334), originalRaid.GetPixel(501, 334));

        state.Sections["client"].Data!["build"] = "71584";
        Assert.Empty(RetailMapImage.TerrainDetails(state, nazjatar));
        state.Sections["client"].Data!["build"] = "71586";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Empty(RetailMapImage.TerrainDetails(state, overview));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, overview, gate));
    }

    [Fact]
    public void RetailInteriorArtworkUsesTheExactParentAndOriginalFrame()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var nazjatar = atlas.Maps.Single(map => map.Id == 1355);
        var ardenweald = atlas.Maps.Single(map => map.Id == 1565);
        var charts = RetailMapImage.InteriorArtwork(state, nazjatar);
        Assert.Equal(new[] { "Chitterspine Grotto", "Deepsea Slave Pen", "Zin-Azshari" },
            charts.Select(chart => chart.Label));
        Assert.Equal(new[] { 1500, 1524, 1499 }, charts.Select(chart => chart.MapId));
        Assert.Contains(RetailMapImage.InteriorArtwork(state, ardenweald), chart => chart.MapId == 1829);
        var grotto = charts[0];
        Assert.Equal(1303, grotto.ArtId);
        using var preview = RetailMapImage.InteriorBackground(state, nazjatar, grotto);
        using var original = RetailMapImage.IndexedBackground(atlas, atlas.Maps.Single(map => map.Id == grotto.MapId));
        Assert.NotNull(preview);
        Assert.NotNull(original);
        Assert.Equal(original.Size, preview.Size);
        Assert.Equal(original.GetPixel(300, 200), preview.GetPixel(300, 200));
        Assert.Null(RetailMapImage.InteriorBackground(state, ardenweald, grotto));
        Assert.Null(RetailMapImage.InteriorBackground(state, nazjatar, grotto with { ArtId = 1317 }));
        Assert.Empty(RetailMapImage.InteriorArtwork(RetailTests.State(false), nazjatar));
        Assert.Null(RetailMapImage.InteriorBackground(RetailTests.State(false), nazjatar, grotto));

        state.Sections["client"].Data!["build"] = "71584";
        Assert.Empty(RetailMapImage.InteriorArtwork(state, nazjatar));
        Assert.Null(RetailMapImage.InteriorBackground(state, nazjatar, grotto));

        state.Sections["client"].Data!["build"] = "71586";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Empty(RetailMapImage.InteriorArtwork(state, nazjatar));
        Assert.Null(RetailMapImage.InteriorBackground(state, nazjatar, grotto));
    }

    [Theory]
    [InlineData(226, 1371, 13)]
    [InlineData(227, 1372, 25)]
    [InlineData(228, 1380, 23)]
    [InlineData(229, 1374, 18)]
    public void RetailGnomereganHeritageUsesItsPlacedModelFloor(int standardUi, int heritageUi, int groups)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.Maps, map => map.Id == heritageUi);
        var standard = Assert.Single(atlas.Floors, map => map.Instance?.UiMapId == standardUi);
        Assert.True(atlas.IsGnomereganHeritageArtwork(heritageUi));
        Assert.False(atlas.IsGnomereganHeritageArtwork(standardUi));
        Assert.Equal(groups, atlas.TerrainPreview(heritageUi)?.Source.ModelAssignmentIds?.Length);
        using var native = RetailMapImage.TerrainArtworkBackground(state, map);
        using var ordinary = RetailMapImage.InstanceBackground(atlas, standard);
        Assert.NotNull(native);
        Assert.NotNull(ordinary);
        Assert.NotEqual(ordinary.GetPixel(10, 10), native.GetPixel(10, 10));
        Assert.Null(RetailMapImage.TerrainArtworkBackground(RetailTests.State(false), map));
        state.Sections["client"].Data!["build"] = "71584";
        Assert.Null(RetailMapImage.TerrainArtworkBackground(state, map));
    }

    [Theory]
    [InlineData(123, 1334, 1478, 10176, 2118, 2334062, "Battle for Wintergrasp", 1002, 668)]
    [InlineData(588, 1478, 1334, 8485, 1191, 939189, "Epic Battleground", 573, 1002)]
    [InlineData(1525, 1688, 1689, 13556, 2278, 3074621, "The Master of Lies", 768, 576)]
    [InlineData(1536, 1689, 1724, 13313, 2362, 3446043, "Assault on the House of Rituals", 960, 768)]
    [InlineData(1565, 1603, 2005, 12924, 2303, 3221063, "Battle for Tirna Glayn", 576, 384)]
    [InlineData(1565, 2005, 1603, 13619, 2464, 3994581, "Battle of Ardenweald", 576, 576)]
    [InlineData(2393, 2605, 2395, 16948, 3071, 7725080, "Aqir Attack", 768, 768)]
    public void AssignedVariantTerrainUsesTheExactVariantUnderTheGeographicMap(int parentId, int variantId,
        int otherMapId, int areaId, int worldId, int wdtId, string label, int width, int height)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var parent = Assert.Single(atlas.Maps, map => map.Id == parentId);
        var variant = Assert.Single(atlas.Maps, map => map.Id == variantId);
        var otherMap = Assert.Single(atlas.Maps, map => map.Id == otherMapId);
        Assert.Equal(parent.Id, atlas.GeographicMapId(variant.Id));
        Assert.Contains(atlas.Versions(parent.Id), version => version.MapId == variant.Id && version.Label == label);

        var terrain = Assert.Single(RetailMapImage.TerrainDetails(state, variant), view => view.AreaId == areaId);
        Assert.Equal($"{label} · Terrain", terrain.Name);
        Assert.Equal(worldId, terrain.Source.GameMapId);
        Assert.Equal(wdtId, terrain.Source.WdtFileId);
        Assert.True(terrain.IsParentMap(variant.Id));
        Assert.False(terrain.Positioned);
        Assert.Contains(terrain, RetailMapImage.TerrainDetails(state, parent));
        using var bitmap = Assert.IsType<System.Drawing.Bitmap>(RetailMapImage.TerrainDetailBackground(state, variant, terrain));
        Assert.Equal((width, height), (bitmap.Width, bitmap.Height));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, otherMap, terrain));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), variant, terrain));
        state.Sections["client"].Data!["build"] = "71427";
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, variant, terrain));
    }

    [Fact]
    public void ExoramasTerrainDoesNotUseTheVortrexxisIdentity()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var vortrexxis = Assert.Single(atlas.Maps, map => map.Id == 1724);
        var maldraxxus = Assert.Single(atlas.Maps, map => map.Id == 1536);
        var interior = Assert.Single(RetailMapImage.ModelDetails(state, vortrexxis));
        Assert.Empty(RetailMapImage.ModelDetails(state, vortrexxis, positioned: true));
        Assert.Empty(RetailMapImage.ExteriorDetails(state, maldraxxus));
        using var chamber = RetailMapImage.ModelDetail(state, vortrexxis, interior);
        Assert.NotNull(chamber);
        Assert.Equal((512, 512), (chamber.Width, chamber.Height));

        var detail = Assert.Single(RetailMapImage.TerrainDetails(state, maldraxxus), view => view.AreaId == 13505);
        Assert.Equal("Exoramas · Exterior", detail.Name);
        Assert.Null(detail.RelatedUiMapId);
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, vortrexxis, detail));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), maldraxxus, detail));
        var mismatched = RetailTests.State();
        mismatched.Sections["client"].Data!["build"] = "71427";
        Assert.Null(RetailMapImage.TerrainDetailBackground(mismatched, maldraxxus, detail));
        using var exterior = RetailMapImage.TerrainDetailBackground(state, maldraxxus, detail);
        Assert.NotNull(exterior);
        Assert.Equal((1002, 668), (exterior.Width, exterior.Height));

        var citadel = Assert.Single(RetailMapImage.TerrainDetails(state, vortrexxis), view => view.AreaId == 12820);
        Assert.Equal("Vortrexxis · Exterior model", citadel.Name);
        Assert.False(citadel.Positioned);
        Assert.Contains(citadel, RetailMapImage.TerrainDetails(state, maldraxxus));
        using var model = RetailMapImage.TerrainDetailBackground(state, vortrexxis, citadel);
        Assert.NotNull(model);
        Assert.Equal((1002, 668), (model.Width, model.Height));
        Assert.Null(RetailMapImage.TerrainDetailBackground(mismatched, vortrexxis, citadel));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), vortrexxis, citadel));

        using var pack = GameFiles.Open("Retail.minimap-frames.zip");
        using var archive = new System.IO.Compression.ZipArchive(pack!);
        Assert.Null(archive.GetEntry("1724-positioned-51380.json"));
        using var input = archive.GetEntry("terrain-13505.json")!.Open();
        using var receipt = System.Text.Json.JsonDocument.Parse(input);
        var terrain = receipt.RootElement;
        Assert.Equal(1536, terrain.GetProperty("mapId").GetInt32());
        Assert.Equal(28138588, terrain.GetProperty("placementId").GetInt32());
        Assert.Equal(111406, terrain.GetProperty("modelNameRecordId").GetInt32());
        Assert.Equal(5, terrain.GetProperty("placement")[16].GetInt32());
        Assert.Equal(new[] { 2853794, 2853795 }, terrain.GetProperty("tiles").EnumerateArray().Select(tile => tile[2].GetInt32()));
    }

    [Theory]
    [InlineData(13340, "Nurakkir · Crash site", 71, 4)]
    [InlineData(12777, "Ossein Foundry · Terrain", 259, 9)]
    public void MaldraxxusTerrainDetailsUseTheirOwnNativeArea(int area, string name, int chunks, int tiles)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var parent = atlas.Maps.Single(map => map.Id == 1536);
        var otherPhase = atlas.Maps.Single(map => map.Id == 1689);
        var detail = Assert.Single(RetailMapImage.TerrainDetails(state, parent), view => view.AreaId == area);
        Assert.Equal(name, detail.Name);
        Assert.Null(detail.RelatedUiMapId);
        Assert.Equal(((int?)47601, 2222, 2852007), (detail.Source.AssignmentId, detail.Source.GameMapId, detail.Source.WdtFileId));
        using var rendered = RetailMapImage.TerrainDetailBackground(state, parent, detail);
        Assert.NotNull(rendered);
        Assert.Equal((1002, 668), (rendered.Width, rendered.Height));
        Assert.Null(RetailMapImage.TerrainDetailBackground(state, otherPhase, detail));
        Assert.Null(RetailMapImage.TerrainDetailBackground(RetailTests.State(false), parent, detail));

        using var pack = GameFiles.Open("Retail.minimap-frames.zip");
        using var archive = new System.IO.Compression.ZipArchive(pack!);
        using var receiptStream = archive.GetEntry($"terrain-{area}.json")!.Open();
        using var receipt = System.Text.Json.JsonDocument.Parse(receiptStream);
        Assert.Equal(chunks, receipt.RootElement.GetProperty("areaChunks").GetInt32());
        Assert.Equal(tiles, receipt.RootElement.GetProperty("tiles").GetArrayLength());
    }

    [Theory]
    [InlineData(1724, "Vortrexxis", 2277, 0, 1536, new[] { 51380 }, new[] { 63572 })]
    [InlineData(1728, "The Runecarver", 2162, 28636877, 1705, new[] { 51481, 51482 }, new[] { 63739, 63740 })]
    public void RetailRootModelDetailsStayInTheirOwnDisplayMap(int id, string name, int gameMap,
        int placement, int otherMapId, int[] assignments, int[] groups)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.BrowseMaps, map => map.Id == id && map.Name == name);
        var other = Assert.Single(atlas.Maps, map => (map.Instance?.UiMapId ?? map.Id) == otherMapId);
        var details = RetailMapImage.ModelDetails(state, map);
        Assert.Equal(assignments, details.Select(detail => detail.AssignmentId!.Value));
        Assert.Equal(groups, details.Select(detail => detail.ModelGroupId!.Value));
        Assert.Null(RetailMapImage.MinimapBackground(atlas, map));
        Assert.Null(RetailMapImage.IndexedBackground(atlas, map));
        using var overview = RetailMapImage.ModelDetailOverview(state, map);
        Assert.NotNull(overview);
        Assert.Equal((24 + assignments.Length * 536, 560), (overview.Width, overview.Height));
        Assert.Null(RetailMapImage.ModelDetailOverview(RetailTests.State(false), map));
        Assert.Null(atlas.Hierarchy.Project(new(.3, .4), id, other.Id));
        foreach (var detail in details)
        {
            Assert.Equal(gameMap, detail.GameMapId);
            Assert.Equal(placement, detail.ModelPlacementId);
            Assert.Null(RetailMapImage.ModelDetail(state, other, detail));
            Assert.Null(RetailMapImage.ModelDetail(state, map, detail with { ModelPlacementId = null }));
            Assert.Null(RetailMapImage.ModelDetail(RetailTests.State(false), map, detail));
            using var image = RetailMapImage.ModelDetail(state, map, detail);
            Assert.NotNull(image);
            Assert.Equal((512, 512), (image.Width, image.Height));
            Assert.True(Enumerable.Range(1, 15).SelectMany(x => Enumerable.Range(1, 15)
                .Select(y => image.GetPixel(x * 32, y * 32).ToArgb())).Distinct().Count() > 16);
        }
    }

    [Fact]
    public void RunecarverModelShowsTheCenterAndOuterStatuesInOneLocalFrame()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var map = Assert.Single(atlas.BrowseMaps, map => map.Id == 1728);
        var other = Assert.Single(atlas.Maps, map => map.Id == 1724);
        using var image = RetailMapImage.ModelLocalOverview(state, map);
        Assert.NotNull(image);
        Assert.Equal((1002, 668), (image.Width, image.Height));
        Assert.InRange(image.GetPixel(500, 340).B, 155, 185);
        Assert.InRange(image.GetPixel(230, 345).G, 50, 67);
        Assert.InRange(image.GetPixel(100, 400).G, 17, 29);

        Assert.Null(RetailMapImage.ModelLocalOverview(state, other));
        Assert.Null(RetailMapImage.ModelLocalOverview(RetailTests.State(false), map));
        state.Sections["client"].Data!["build"] = "71427";
        Assert.Null(RetailMapImage.ModelLocalOverview(state, map));
    }

    [Fact]
    public void ForbiddenReachKeepsSeparateSourceFramesInTheSameVersionMenu()
    {
        var atlas = RetailAtlas.For(RetailTests.State());
        int[] liveIds = [2118, 2131, 2151];
        int[] versionIds = [2026, 2107, .. liveIds];
        foreach (var id in versionIds)
        {
            var versions = atlas.Versions(id);
            Assert.Equal(versionIds, versions.Select(version => version.MapId).Order());
            Assert.Equal(versionIds.Length, versions.Select(version => version.Label).Distinct().Count());
            Assert.Equal(2118, versions[0].MapId);
            Assert.Equal(2118, atlas.GeographicMapId(id));
        }
        Assert.Equal(3, liveIds.Select(id => atlas.FlightArt[id]).Distinct().Count());
        Assert.All(liveIds, id => Assert.DoesNotContain(MapCatalog.For(RetailTests.State(false)), map => map.Id == id));
    }

    [Fact]
    public void ForbiddenReachDragonIslesRestoresTheMissingNativeExplorationTiles()
    {
        using var pack = GameFiles.Open("Retail.RevealedMaps.3.zip");
        Assert.NotNull(pack);
        using var archive = new System.IO.Compression.ZipArchive(pack);
        using var stream = archive.GetEntry("2151.json")!.Open();
        using var manifest = System.Text.Json.JsonDocument.Parse(stream);
        var receipt = manifest.RootElement;
        Assert.Equal(2151, receipt.GetProperty("mapId").GetInt32());
        Assert.Equal(1781, receipt.GetProperty("artId").GetInt32());
        var restored = receipt.GetProperty("recoveredOverlayTiles").GetProperty("overlays").EnumerateArray().ToArray();
        Assert.Equal(new[] { 4811, 4814 }, restored.Select(overlay => overlay.GetProperty("overlayId").GetInt32()).Order());
        var tiles = restored.SelectMany(overlay => overlay.GetProperty("tiles").EnumerateArray())
            .Select(tile => tile.GetProperty("fileId").GetInt32()).Order();
        Assert.Equal(Enumerable.Range(5047279, 6).Concat(Enumerable.Range(5047286, 16)), tiles);

        var atlas = RetailAtlas.For(RetailTests.State());
        var map = Assert.Single(atlas.BrowseMaps, map => map.Id == 2151 && map.Instance is null);
        using var picture = RetailMapImage.Create(map, Path.GetTempPath(), out var build, out var minimap);
        Assert.NotNull(picture);
        Assert.Equal(atlas.Build, build);
        Assert.False(minimap);
        Assert.Equal(new System.Drawing.Size(1920, 1280), picture.Size);
        Assert.InRange(picture.GetPixel(427, 895).R, 136, 152);
        Assert.InRange(picture.GetPixel(741, 686).R, 57, 78);
    }

    [Fact]
    public void KareshRestoresTheMissingNativeExplorationTiles()
    {
        using var pack = GameFiles.Open("Retail.RevealedMaps.3.zip");
        Assert.NotNull(pack);
        using var archive = new System.IO.Compression.ZipArchive(pack);
        using var stream = archive.GetEntry("2371.json")!.Open();
        using var manifest = System.Text.Json.JsonDocument.Parse(stream);
        var receipt = manifest.RootElement;
        Assert.Equal(2371, receipt.GetProperty("mapId").GetInt32());
        Assert.Equal(1923, receipt.GetProperty("artId").GetInt32());
        var recovered = receipt.GetProperty("recoveredOverlayTiles").GetProperty("overlays").EnumerateArray().ToArray();
        Assert.Equal(new[] { 4930, 4935, 4937 }, recovered.Select(overlay => overlay.GetProperty("overlayId").GetInt32()).Order());
        var tiles = recovered.SelectMany(overlay => overlay.GetProperty("tiles").EnumerateArray())
            .Select(tile => tile.GetProperty("fileId").GetInt32()).Order();
        Assert.Equal(new[] { 7002084, 7002085, 7002086, 7002087, 7002094, 7002095, 7002096, 7002097, 7002121, 7002126, 7002133 }, tiles);

        var atlas = RetailAtlas.For(RetailTests.State());
        var map = Assert.Single(atlas.BrowseMaps, map => map.Id == 2371 && map.Instance is null);
        using var picture = RetailMapImage.Create(map, Path.GetTempPath(), out var build, out var minimap);
        Assert.NotNull(picture);
        Assert.Equal(atlas.Build, build);
        Assert.False(minimap);
        Assert.Equal(new System.Drawing.Size(1920, 1280), picture.Size);
        Assert.InRange(picture.GetPixel(1249, 1181).R, 105, 117);
    }

    [Theory]
    [InlineData(1452, "The Barrow Deeps entrance", 0.4962, 0.4739)]
    [InlineData(2482, "Hyjal Summit entrance", 0.8532, 0.3302)]
    public void ForeverRaidEntrancesUseTheirOwnOutdoorMap(int id, string name, double x, double y)
    {
        var map = Assert.Single(MapCatalog.For(RetailTests.State(false)), map => map.Id == id);
        var entrance = Assert.Single(map.Points, point => point.Name == name);
        Assert.Equal((id, x, y), (entrance.MapId, entrance.X, entrance.Y));
        Assert.Contains("ForeverDungeonRoutes", entrance.SourceUrl);
        Assert.DoesNotContain(MapCatalog.For(RetailTests.State()).SelectMany(map => map.Points), point => point.Id == entrance.Id);
    }

    [Fact]
    public void RetailMinimapCanFollowARevealedFloorWithoutProjectingTheParentPosition()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var snapshot = new PlayerMapSnapshot(1543, "The Maw", new(.4, .5), null, 100, [], "available",
            MapObservedAt: 100, MinimapMapId: 1716, MinimapObservedAt: 100);
        var floor = atlas.MinimapDisplayMap(state, snapshot);
        Assert.NotNull(floor);
        Assert.Equal(1716, floor.Id);
        Assert.Null(atlas.Hierarchy.VisiblePosition(snapshot.Position, snapshot.MapId, floor.Id));
        Assert.Null(atlas.MinimapDisplayMap(state, snapshot with { MapObservedAt = 101 }));
        Assert.Null(atlas.MinimapDisplayMap(state, snapshot with { MapId = 84 }));
        Assert.Null(atlas.MinimapDisplayMap(RetailTests.State(false), snapshot));
        state.Sections["client"].Data!["build"] = "71585";
        Assert.Null(atlas.MinimapDisplayMap(state, snapshot));
    }

    [Fact]
    public void RetailDisplayOnlyMapsStayLocalAndAspectResetsOnEditionSwitch()
    {
        var atlas = RetailAtlas.For(RetailTests.State());
        var cave = Assert.Single(atlas.Maps, m => m.Id == 2);
        Assert.DoesNotContain(cave, atlas.World);
        Assert.DoesNotContain(atlas.WorldLinks, link => link.MapId == cave.Id);
        Assert.Null(atlas.Hierarchy.Find(cave.Id)?.Bounds);
        Assert.Null(RetailMapImage.IndexedBackground(atlas, cave with { SourceUrl = "other" }));
        using var canvas = new MapCanvas { RetailTargets = true };
        canvas.SetArt(RetailMapImage.IndexedBackground(atlas, atlas.World.Single(m => m.Id == 985)));
        Assert.Equal(1d, canvas.View.Aspect);
        canvas.RetailTargets = false;
        canvas.SetArt(null);
        Assert.Equal(1.5d, canvas.View.Aspect);
    }

    [Fact]
    public void StockadeUsesIndexedFloorWhenNoCommunityImageExists()
    {
        var atlas = RetailAtlas.For(RetailTests.State());
        var floor = Assert.Single(atlas.Floors, map => map.Instance?.UiMapId == 225);
        Assert.Equal(34, floor.Instance!.GameMapId);
        Assert.Null(atlas.Artwork(floor.Id));
        var root = Directory.CreateTempSubdirectory("retail-floor-");
        try
        {
            using var expected = RetailMapImage.InstanceBackground(atlas, floor);
            using var actual = RetailMapImage.Create(floor, root.FullName);
            Assert.NotNull(expected);
            Assert.NotNull(actual);
            Assert.Equal(expected.GetPixel(501, 334), actual.GetPixel(501, 334));
            var mismatch = floor with { Instance = floor.Instance with { ClientKey = "Forever/1.60.1/71542" } };
            Assert.Null(RetailMapImage.InstanceBackground(atlas, mismatch));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task PlayerStrategiesAreScopedEvenWithTheSameLocalDatabase()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var store=new SqliteCharacterStore(root.FullName);
            var forever=await store.LoadPlayerStrategyAsync(default);
            var retail=await store.LoadPlayerStrategyAsync(default,true);
            Assert.NotEqual(forever.Id,retail.Id);
            await store.SavePlayerStrategyAsync(retail with {Version=1,Description="Retail only"},0,default);
            Assert.Equal("Retail only",(await store.LoadPlayerStrategyAsync(default,true)).Description);
            Assert.Equal(forever,await store.LoadPlayerStrategyAsync(default));
            await Assert.ThrowsAsync<ProtocolException>(()=>store.SaveStrategicStateAsync(
                RetailTests.State(), forever with { Version=1 },0,default));
        }
        finally {root.Delete(true);}
    }

    [Theory]
    [InlineData(true,"https://www.wowhead.com/de/forever/quest=7")]
    [InlineData(true,"https://nether.wowhead.com/tooltip/item/7?dataEnv=16")]
    [InlineData(false,"https://wago.tools/db2/UiMap?build=12.1.7.71586")]
    [InlineData(false,"https://thesaltybobber.com/data/catch-tables-retail.json")]
    [InlineData(true,"https://github.com/tr0tsky0/Mapzeroth/tree/main/Data/Forever")]
    public void ConflictingSourceIsRejectedInBothDirections(bool retail,string url)
    {
        Assert.True(GameProduct.ConflictingSource(new(url),retail));
        Assert.False(GameProduct.ConflictingSource(new(url),!retail));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MismatchedObservationsAndReferencesDoNotEnterTheOtherProduct(bool retail)
    {
        var state = RetailTests.State(retail);
        var current = SqliteKnowledgeStore.ClientKey(state)!;
        var other = SqliteKnowledgeStore.ClientKey(RetailTests.State(!retail))!;
        var foreignSource = GameProduct.Wowhead(!retail) + "quest=1";
        var snapshot = new GameDataSnapshot([
            new("pois","valid","Same edition",new {},new("fixture",current)),
            new("pois","same-id","Different edition",new {},new("fixture",other)),
            new("pois","wrong-url","Mislabelled",new {},new("fixture",current,
                Sources:[new(foreignSource,"",100)]))
        ],current,100);
        Assert.Equal("valid", Assert.Single(snapshot.Rows).Id);
        Assert.Empty(WorldProgress.Network(state,FlightReferences.For(RetailTests.State(!retail))).Eligible);
        state.Sections["travel"] = new("available",100,new()
        {
            ["clientKey"] = current,
            ["fares"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["sourceClientKey"] = other })
        });
        var update = new ContextUpdate(1,"snapshot",state.CharacterId,"one","batch",0,1,100,state.Sections,[]);
        Assert.Throws<ProtocolException>(() => ContextMerger.Apply(null,update));
        Assert.Throws<ProtocolException>(() => GameProduct.ResearchContext(state));
    }

    [Fact]
    public void EveryPublicRecordHasAnExplicitEditionEvenWhenPublisherBuildIsUnknown()
    {
        var retail = RetailTests.State();
        var forever = RetailTests.State(false);
        var retailRecords = GameDataReferenceCatalog.Capture(retail,"").ToList();
        Assert.NotEmpty(retailRecords);
        Assert.All(retailRecords, r => Assert.Equal("Retail", r.Provenance.SourceEdition));
        var unknown = new GameDataRecord("pois","ambiguous","Ambiguous",new {},new("Unknown publisher"));
        Assert.Empty(new GameDataSnapshot([unknown], RetailAtlas.Client,100).Rows);
        Assert.Empty(new GameDataSnapshot([unknown], SqliteKnowledgeStore.ClientKey(forever),100).Rows);
        Assert.Empty(new GameDataSnapshot(retailRecords, null,100).Rows);
        Assert.Empty(new GameDataSnapshot(retailRecords,SqliteKnowledgeStore.ClientKey(forever),100).Rows);
        var general = new CharacterState { CharacterId = ObservationEngine.GeneralChat };
        Assert.Empty(GameDataReferenceCatalog.Capture(general,""));
        Assert.Empty(GameDataReferences.Capture(general));
    }

    [Fact]
    public void GatheringUsesTerrainEvenWhenSearchFramesAnOverlay()
    {
        var atlas=RetailAtlas.For(RetailTests.State());
        var views=atlas.SearchAreas.Where(v=>v.SearchBounds!=null && atlas.TerrainRegion(v)!=null).ToArray();
        output.WriteLine($"Overlay terrain regions={views.Length}, maps={views.Select(v=>v.MapId).Distinct().Count()}");
        var view=views.First(v=>atlas.TerrainRegion(v)!.Parts.Any(part=>!v.SearchBounds!.Contains(part.Apply(new(.5,.5)))));
        var region=atlas.TerrainRegion(view)!;
        Assert.Null(atlas.TerrainFocus(view));
        Assert.Null(atlas.TerrainRegion(view with {Conditional=true}));
        Assert.Null(atlas.TerrainRegion(view with {InteriorMap=1}));
        Assert.Null(atlas.TerrainRegion(view with {TerrainWorld=-1}));
        var strip=region.Parts.First(part=>!view.SearchBounds!.Contains(part.Apply(new(.5,.5))));
        var entry=new RetailMaterials.Entry(1,"Material",view.MapId,view.Zone,"Mining","Node",1,null,null){Line=186,Minimum=1};
        var reports=new RetailMaterials.AreaReports([entry]);
        reports.Collect(atlas,new() {[(view.MapId,"Mining","Node")]=
            [strip.Apply(new(.25,.5)),strip.Apply(new(.5,.5)),strip.Apply(new(.75,.5))]});
        Assert.Contains(reports.For(entry),a=>a.Name==view.Name && a.Region==region);
    }

    [Fact]
    public void ReportedAreasRequireThreeDistinctSitesAndOneSkillRule()
    {
        var atlas=RetailAtlas.For(RetailTests.State());
        var view=Assert.Single(atlas.SearchAreas,a=>a.MapId==37 && a.Name=="Mirror Lake Orchard");
        var strip=atlas.TerrainFocus(view)!.Parts[0];
        var entry=new RetailMaterials.Entry(1,"Material",37,"Zone","Mining","Node",1,null,null){Line=186,Minimum=1};
        var a=strip.Apply(new(.25,.5));
        var b=strip.Apply(new(.5,.5));
        var c=strip.Apply(new(.75,.5));
        var samples=new Dictionary<(int,string,string),HashSet<MapPoint>>
            { [(37,"Mining","Node")]=[a,b,a] };
        var reports=new RetailMaterials.AreaReports([entry]);
        reports.Collect(atlas,samples);
        Assert.Empty(reports.For(entry));
        samples.Values.Single().Add(c);
        reports.Collect(atlas,samples);
        Assert.Contains(reports.For(entry),area=>area.Name==view.Name);
        Assert.Empty(reports.For(entry with {MapId=38}));
        var conflicting=new RetailMaterials.AreaReports([entry,entry with {Minimum=2}]);
        conflicting.Collect(atlas,samples);
        Assert.Empty(conflicting.For(entry));
    }

    [Fact]
    public void OptionalMatFinderCompanionGatherMateArchives()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var bad=Path.Combine(root.FullName,"other.zip");
            File.WriteAllBytes(bad,new byte[1096306]);
            Assert.Throws<InvalidDataException>(()=>RetailMaterials.ImportGathering(root.FullName,[bad,bad]));
            var state=RetailTests.State();
            var atlas=RetailAtlas.For(state);
            Assert.Empty(RetailMaterials.Gathering(root.FullName,atlas));
            if (Environment.GetEnvironmentVariable("RETAIL_GATHERING_FIXTURE") is not {} path) return;
            RetailMaterials.ImportGathering(root.FullName,[Path.Combine(path,"GatherMate2-1.52.7.zip"),
                Path.Combine(path,"GatherMate2_Data-v42.0.zip")]);
            var pins=RetailMaterials.Gathering(root.FullName,atlas);
            Assert.DoesNotContain(pins,p=>!p.Valid);
            Assert.Equal(33237,pins.Count(p=>p.Category=="Mining"));
            Assert.Equal(11516,pins.Count(p=>p.Category=="Herbalism"));
            Assert.Equal(5341,pins.Count(p=>p.Category=="Landmark"));
            foreach (var category in new[]{"Mining","Herbalism","Landmark"})
            {
                var group=pins.Where(p=>p.Category==category).ToArray();
                output.WriteLine($"{category} sites={group.Length}, maps={group.Select(p=>p.MapId).Distinct().Count()}");
                Assert.NotEmpty(group);
            }
            Assert.Empty(RetailMaterials.GatheringRecords(root.FullName,RetailTests.State(false),atlas));
            Assert.Empty(RetailMaterials.GatheringRecords(root.FullName,state,atlas));
            var pin=pins.First(p=>p.Category=="Mining");
            var line=atlas.SkillLines[pin.RequiredSkillId!.Value];
            state.Sections["professionSpecializations"]=new("partial",110,new()
            {
                ["professions"]=new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
                {
                    ["professionID"]=line.Id,["parentProfessionID"]=line.Parent,
                    ["skillLevel"]=pin.GatheringRequiredSkill,["maxSkillLevel"]=100
                })
            });
            Assert.Contains(RetailMaterials.GatheringRecords(root.FullName,state,atlas),r=>r.Id==pin.Id);
            if (Environment.GetEnvironmentVariable("RETAIL_MATFINDER_FIXTURE") is {} archive)
            {
                RetailMaterials.Import(root.FullName,archive);
                var entries=RetailMaterials.Load(root.FullName,atlas);
                var reports=new RetailMaterials.AreaReports(entries);
                var fishingMaps=RetailMaterials.Candidates(entries,atlas).Where(p=>p.RequiredSkillId==356).Select(p=>p.MapId)
                    .Union(pins.Where(p=>p.RequiredSkillId==356).Select(p=>p.MapId)).Count();
                output.WriteLine($"Combined fishing object maps={fishingMaps}");
                Assert.True(fishingMaps>=80);
                var retained=RetailMaterials.Gathering(root.FullName,atlas,reports);
                Assert.Equal(pins.Count,retained.Count);
                var allSkills=RetailTests.State();
                var ranks=new System.Text.Json.Nodes.JsonArray();
                foreach(var skill in atlas.SkillLines.Values.Where(s=>s.Parent is 182 or 186))
                    ranks.Add(new System.Text.Json.Nodes.JsonObject { ["professionID"]=skill.Id,
                        ["parentProfessionID"]=skill.Parent,["skillLevel"]=1,["maxSkillLevel"]=100 });
                allSkills.Sections["professionSpecializations"]=new("partial",110,new(){["professions"]=ranks});
                var areas=RetailMaterials.Zones(entries,allSkills,reports:reports).Where(p=>p.TerrainParts.Count>0).ToArray();
                Assert.NotEmpty(areas);
                foreach(var kind in new[]{"Mining","Herbalism"})
                {
                    var maps=areas.Where(p=>p.Detail.StartsWith(kind)).Select(p=>p.MapId).Distinct().ToArray();
                    var total=maps.Union(pins.Where(p=>p.Category==kind).Select(p=>p.MapId)).Count();
                    output.WriteLine($"Gathering areas {kind} maps={maps.Length}, with sites={total}");
                    Assert.NotEmpty(maps);
                }
                Assert.All(areas,p=>{
                    Assert.Empty(p.Sources);
                    Assert.Contains("areas only",p.Detail);
                    Assert.Contains(RetailMaterials.DataUrl,p.AreaSource);
                    Assert.True(p.Reached(p.MapId,p.TerrainParts[0].Apply(new(.5,.5))));
                });
                Assert.DoesNotContain(RetailMaterials.Zones(entries,RetailTests.State(),reports:reports),p=>p.TerrainParts.Count>0);
                Assert.Empty(RetailMaterials.Zones(entries,RetailTests.State(false),reports:reports));
                var reported=RetailMaterials.Records(root.FullName,allSkills,atlas)
                    .Where(r=>r.Data is System.Text.Json.Nodes.JsonObject obj && obj["reportedAreas"]!=null).ToArray();
                Assert.NotEmpty(reported);
                Assert.All(reported,r=>{
                    var obj=(System.Text.Json.Nodes.JsonObject)r.Data;
                    Assert.NotEmpty(obj["reportedAreas"]!["names"]!.AsArray());
                    Assert.NotNull(obj["reportedAreas"]!["areaTable"]);
                    Assert.Null(obj["reportedPoint"]);
                    Assert.Null(obj["spots"]);
                });
                allSkills.Sections["client"].Data!["build"]="71587";
                Assert.Empty(RetailMaterials.Zones(entries,allSkills,reports:reports));
                var lines=new System.Text.Json.Nodes.JsonArray();
                foreach (var id in pins.Select(p=>p.RequiredSkillId!.Value).Distinct().Where(atlas.SkillLines.ContainsKey))
                    lines.Add(new System.Text.Json.Nodes.JsonObject { ["professionID"]=id,
                        ["parentProfessionID"]=atlas.SkillLines[id].Parent,["skillLevel"]=1,["maxSkillLevel"]=100 });
                state.Sections["professionSpecializations"].Data!["professions"]=lines;
                var places=Place.Locations(RetailMaterials.Representatives(pins),state);
                var aliases=RetailMaterials.Zones(entries,state,places).Where(p=>p.Center!=null).ToArray();
                output.WriteLine($"GatherMate item aliases={aliases.Length}, zones={aliases.Select(a=>a.MapId).Distinct().Count()}");
                Assert.NotEmpty(aliases);
                Assert.All(aliases,p=>Assert.All(p.Sources,s=>Assert.Equal(RetailMaterials.DataUrl,s.SourceUrl)));
                var records=RetailMaterials.Records(root.FullName,state,atlas).ToArray();
                var alias=aliases.First();
                var location=alias.Sources.First();
                var query=new GameDataToolSession(new GameDataSnapshot(records,RetailAtlas.Client,111));
                var response=query.Invoke("game_data_query",new()
                    {["dataset"]="pois",["text"]=alias.Name,["mapId"]=alias.MapId});
                Assert.True(response["success"]!.GetValue<bool>());
                var page=System.Text.Json.Nodes.JsonNode.Parse(response["contentItems"]![0]!["text"]!.GetValue<string>())!;
                var match=Assert.Single(page["records"]!.AsArray(),r=>r!["id"]!.ToString()==location.Id)!;
                var details=match["data"]!;
                Assert.Equal(RetailMaterials.DataUrl,details["sourceUrl"]!.ToString());
                Assert.Equal(RetailMaterials.Digest,details["reportedAssociations"]!["sha256"]!.ToString());
                Assert.Contains(details["reportedAssociations"]!["items"]!.AsArray(),i=>i!["item"]!.ToString()==alias.Name);
                Assert.InRange(details["spots"]!.AsArray().Count,1,20);
                var proof=match["provenance"] ?? page["records"]![match["provenanceFrom"]!.GetValue<int>()]!["provenance"];
                Assert.Equal(records.Single(r=>r.Id==location.Id).Provenance.SourceRevision,proof!["sourceRevision"]!.ToString());
                Assert.True(proof["requiresCurrentBuildVerification"]!.GetValue<bool>());
            }
            state.Sections["client"].Data!["build"]="71587";
            Assert.Empty(RetailMaterials.GatheringRecords(root.FullName,state,atlas));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void OptionalMatFinderArchiveRejectsUnreviewedData()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var bad=Path.Combine(root.FullName,"other.zip");
            File.WriteAllBytes(bad,new byte[856827]);
            Assert.Throws<InvalidDataException>(()=>RetailMaterials.Import(root.FullName,bad));
            var state=RetailTests.State();
            var atlas=RetailAtlas.For(state);
            Assert.Empty(RetailMaterials.Load(root.FullName,atlas));
            if (Environment.GetEnvironmentVariable("RETAIL_MATFINDER_FIXTURE") is not {} path) return;
            RetailMaterials.Import(root.FullName,path);
            var data=RetailMaterials.Load(root.FullName,atlas);
            Assert.Contains(data,e=>e.Kind=="Mining");
            Assert.Contains(data,e=>e.Kind=="Herbalism" && e.MapId==2395);
            Assert.Contains(data,e=>e.Kind=="Fishing" && e.MapId==2395 && e.ReportedPercent>0);
            Assert.Contains(data,e=>e.Kind=="Fishing" && e.ObjectId>0);
            Assert.Empty(RetailMaterials.Records(root.FullName,RetailTests.State(false),atlas));
            var withoutSkills=RetailMaterials.Records(root.FullName,state,atlas).ToArray();
            Assert.All(withoutSkills.Where(r=>r.Category!="Vendor"),r=>{
                Assert.Equal("fishing",r.Dataset);
                var row=System.Text.Json.JsonSerializer.SerializeToNode(r.Data,Protocol.Json)!;
                Assert.Null(row["reportedPoint"]);
            });
            Assert.Equal(3768,data.Count(e=>e.Kind=="Mining"));
            var searchable=atlas.World.Where(m=>m.Points.Count>0).Select(m=>m.Id)
                .Union(atlas.SearchAreas.Select(v=>v.MapId))
                .Union(data.Where(e=>e.Kind=="Fishing" || e.Line.HasValue).Select(e=>e.MapId).OfType<int>())
                .Count(atlas.WorldZones.Contains);
            output.WriteLine($"MatFinder plus static zones={searchable}");
            Assert.True(searchable>=185);
            foreach (var kind in new[]{"Mining","Herbalism","Fishing"})
            {
                var maps=data.Where(e=>e.Kind==kind && (kind=="Fishing" || e.Line.HasValue))
                    .Select(e=>e.MapId).OfType<int>().Where(atlas.WorldZones.Contains).Distinct().Count();
                output.WriteLine($"MatFinder {kind} standard zones={maps}");
                Assert.True(maps>0);
            }
            Assert.Equal(1645,data.Count(e=>e.Kind=="Herbalism"));
            Assert.Equal(1287,data.Count(e=>e.Kind=="Fishing" && e.MapId!=null && e.ReportedPercent.HasValue));
            Assert.Equal(259,data.Count(e=>e.Kind=="Fishing" && e.MapId!=null && e.ObjectId.HasValue));
            var references=FishingCatalogueForm.References(null,data);
            Assert.Equal(1546,references.Count(r=>r.MapId!=null));
            var textOnly=data.Where(e=>e.Kind=="Fishing" && e.MapId==null).ToArray();
            output.WriteLine($"Unmapped reports={textOnly.Length}, named places={textOnly.Select(e=>e.Zone).Distinct().Count()}");
            Assert.Equal(589,textOnly.Length);
            Assert.Contains(textOnly,e=>e.ReportedMapId>0);
            Assert.Contains(textOnly,e=>e.ReportedMapId==null);
            var records=withoutSkills.Where(r=>r.MapId==null && r.Dataset=="fishing").ToArray();
            Assert.Equal(textOnly.Length,records.Length);
            Assert.Equal(records.Length,records.DistinctBy(r=>r.Id).Count());
            Assert.All(records,r=>Assert.Equal("fishing",r.Dataset));
            var frozen=new GameDataSnapshot(records,RetailAtlas.Client,111);
            Assert.Equal(records.Length,frozen.Rows.Count);
            Assert.Empty(new GameDataSnapshot(records,SqliteKnowledgeStore.ClientKey(RetailTests.State(false)),111).Rows);
            Assert.Empty(RetailMaterials.Zones(textOnly,state));
            Assert.Empty(RetailMaterials.Candidates(textOnly,atlas));
            Assert.Contains(references,r=>r.MapId==null && r.Zone=="Frostwall" && r.Count==null);
            Assert.Contains(references,r=>r.MapId==null && r.Spot=="Strange Pool" && r.Total==null);
            var candidates=RetailMaterials.Candidates(data,atlas).ToArray();
            var vendors=candidates.Where(p=>p.Category=="Vendor").ToArray();
            var sales=data.Where(e=>e.Kind=="Vendor").ToArray();
            var priced=sales.Count(e=>e.ReportedCost!=null);
            var locations=Place.Locations(vendors,state);
            var offers=RetailMaterials.Zones(sales,state,locations).Where(p=>p.Center!=null).ToArray();
            output.WriteLine($"MatFinder sales={sales.Length}, items={sales.Select(e=>e.ItemId).Distinct().Count()}, priced={priced}, mapped={sales.Count(e=>e.MapId!=null)}, zones={sales.Select(e=>e.MapId).OfType<int>().Distinct().Count()}, vendor pins={vendors.Length}, pin maps={vendors.Select(p=>p.MapId).Distinct().Count()}, aliases={offers.Length}");
            var foreverZones=MapCatalog.WorldMaps.Where(m=>MapCatalog.ReferenceHierarchy.Maps.Any(l=>l.MapId==m.Id && l.Kind is "Region" or "City")).ToArray();
            var covered=atlas.World.Where(m=>m.Points.Count>0).Select(m=>m.Id)
                .Union(atlas.SearchAreas.Select(v=>v.MapId))
                .Union(data.Where(e=>e.Kind is "Fishing" or "Vendor" || e.Line.HasValue).Select(e=>e.MapId).OfType<int>())
                .Count(atlas.WorldZones.Contains);
            output.WriteLine($"With vendor zones={covered}, Forever static vendor maps={foreverZones.Count(m=>m.Points.Any(p=>p.Category=="Vendor"))}/{foreverZones.Length}");
            Assert.Equal(1425,sales.Length);
            Assert.Equal(1002,sales.Count(e=>e.MapId.HasValue));
            Assert.Equal(251,vendors.Length);
            Assert.Contains(sales,e=>e.Item.Contains('"') && !e.Item.Contains('\\'));
            Assert.Equal(845,priced);
            Assert.Equal(399,sales.Select(e=>e.VendorId).Distinct().Count());
            Assert.Equal(335,sales.Select(e=>e.ItemId).Distinct().Count());
            Assert.NotEmpty(offers);
            Assert.Contains(sales,e=>e.Location.Contains('"') && e.MapId!=null);
            Assert.Contains(sales,e=>e.ReportedCost!=null);
            Assert.Contains(sales,e=>e.Requirement!=null);
            Assert.Contains(sales,e=>e.MapId==null && e.ReportedMapId!=null);
            Assert.All(sales.Where(e=>e.MapId==null),e=>Assert.Null(e.ReportedPoint));
            Assert.All(vendors,p=>{
                Assert.Contains(p.MapId,atlas.UnconditionalZones);
                Assert.True(p.Valid);
                Assert.Null(p.RequiredSkillId);
                Assert.False(p.NextStep);
                Assert.Contains(sales,e=>e.Location==p.Name && e.MapId==p.MapId && e.ReportedPoint==new MapPoint(p.X,p.Y));
            });
            var vendorRows=withoutSkills.Where(r=>r.Category=="Vendor").ToArray();
            Assert.Equal(vendors.Length+sales.Length,vendorRows.Length);
            Assert.Equal(vendorRows.Length,vendorRows.DistinctBy(r=>r.Id).Count());
            var vendorSnapshot=new GameDataSnapshot(vendorRows,RetailAtlas.Client,111);
            Assert.Contains(vendorSnapshot.Rows,r=>r.Json.Contains("reportedCost") && r.Json.Contains("requiresCurrentBuildVerification"));
            Assert.Empty(new GameDataSnapshot(vendorRows,SqliteKnowledgeStore.ClientKey(RetailTests.State(false)),111).Rows);
            var fishing=candidates.Where(p=>p.RequiredSkillId==356).ToArray();
            output.WriteLine($"MatFinder fishing objects={fishing.Length}, maps={fishing.Select(p=>p.MapId).Distinct().Count()}");
            Assert.NotEmpty(fishing);
            Assert.All(fishing,p=>{
                Assert.False(MapRelevance.Includes(p,state));
                Assert.Equal("Landmark",p.Category);
                Assert.Null(p.GatheringNoSkillUpAt);
                var rows=data.Where(e=>"matfinder:node:"+e.ObjectId==p.Id).ToArray();
                Assert.NotEmpty(rows);
                Assert.All(rows,e=>Assert.Equal((p.MapId,new MapPoint(p.X,p.Y)),(e.MapId,e.ReportedPoint)));
            });
            var fish=data.First(e=>e.Kind=="Fishing" && e.ReportedPoint!=null && fishing.Any(p=>p.Id=="matfinder:node:"+e.ObjectId));
            Assert.Empty(RetailMaterials.Candidates([fish,fish with {ReportedPoint=null}],atlas));
            Assert.Empty(RetailMaterials.Candidates([fish,fish with {MapId=fish.MapId+1}],atlas));
            var angler=RetailTests.State();
            var skill=atlas.SkillLines.Values.First(s=>s.Parent==356);
            angler.Sections["professionSpecializations"]=new("partial",110,new()
            {
                ["professions"]=new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
                {
                    ["professionID"]=skill.Id,["parentProfessionID"]=356,["skillLevel"]=1,["maxSkillLevel"]=100
                })
            });
            Assert.Contains(RetailMaterials.Zones(data,angler,Place.Locations(fishing,angler)),
                p=>p.Name==fish.Item && p.MapId==fish.MapId && p.Center==fish.ReportedPoint);
            Assert.Contains(RetailMaterials.Records(root.FullName,angler,atlas),
                r=>r.Id=="matfinder:node:"+fish.ObjectId && r.Dataset=="pois");
            angler.Sections["client"].Data!["build"]="71587";
            Assert.Empty(RetailMaterials.Records(root.FullName,angler,atlas));
            Assert.Empty(RetailMaterials.Zones(data,angler,Place.Locations(fishing,angler)));
            var pins=candidates.Where(p=>p.Category is "Mining" or "Herbalism").ToList();
            output.WriteLine($"MatFinder gathering references={pins.Count}, maps={pins.Select(p=>p.MapId).Distinct().Count()}, mining={pins.Count(p=>p.Category=="Mining")}, herbs={pins.Count(p=>p.Category=="Herbalism")}");
            Assert.Contains(pins,p=>p.Category=="Mining");
            Assert.Contains(pins,p=>p.Category=="Herbalism");
            Assert.All(pins,p=>{
                Assert.False(MapRelevance.Includes(p,state));
                Assert.True(p.GatheringNoSkillUpAt>p.GatheringRequiredSkill);
                var ids=data.Where(e=>"matfinder:node:"+e.ObjectId==p.Id).Select(e=>e.MapId).Distinct();
                Assert.Equal(p.MapId,Assert.Single(ids));
            });
            var candidate=pins.First();
            var line=atlas.SkillLines[candidate.RequiredSkillId!.Value];
            state.Sections["professionSpecializations"]=new("partial",110,new()
            {
                ["visibleExpansions"]=new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
                {
                    ["professionID"]=line.Id,["parentProfessionID"]=line.Parent,
                    ["skillLevel"]=candidate.GatheringRequiredSkill,["maxSkillLevel"]=100
                })
            });
            var record=Assert.Single(RetailMaterials.Records(root.FullName,state,atlas),r=>r.Id==candidate.Id);
            var positioned=Assert.IsType<System.Text.Json.Nodes.JsonObject>(record.Data);
            Assert.Equal(candidate.X,positioned["x"]!.GetValue<double>());
            Assert.NotEmpty(positioned["reportedAssociations"]!["items"]!.AsArray());
            state.Sections["client"].Data!["build"]="71587";
            Assert.Empty(RetailMaterials.Records(root.FullName,state,atlas));
        }
        finally {root.Delete(true);}
    }
}
