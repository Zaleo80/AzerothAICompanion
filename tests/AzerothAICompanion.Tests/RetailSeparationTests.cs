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
        var result=Assert.Single(choices,p=>p.Detail.Contains("#901"));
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
            using var old=Without(GameFiles.Open("Retail.references.zip")!,"ContentTuning.csv");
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
                "WorldMapOverlay.csv","SkillLine.csv","ContentTuning.csv");
            var original=old.ToArray();
            File.WriteAllBytes(path,original);
            RetailAtlas.Restore(root.FullName);
            var restored=RetailAtlas.For(state);
            Assert.Equal(3,FishingReferences.For(state)!.Total);
            Assert.Null(FishingReferences.For(RetailTests.State(false)));
            Assert.Equal(package.BaseLevels.Count,restored.BaseLevels.Count);
            Assert.Equal(package.SkillLines.Count,restored.SkillLines.Count);
            Assert.Equal(package.AreaViews.Count(),restored.AreaViews.Count());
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
            Assert.Contains($"conditional map {v.MapId}",place.Detail);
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
            canvas.MapTargets=RetailMapImage.Targets(atlas.Hierarchy,id);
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
        var atlas = RetailAtlas.For(RetailTests.State());
        Assert.Equal(398, atlas.World.Count);
        Assert.Equal(355, atlas.Floors.Count(m => m.Instance!.Kind == "Dungeon"));
        Assert.Equal(314, atlas.Floors.Count(m => m.Instance!.Kind == "Raid"));
        Assert.Equal(1974, atlas.Maps.Select(m => m.Instance?.UiMapId ?? m.Id).Distinct().Count());
        Assert.Contains(atlas.Floors, m => m.Points.Count == 0 && m.Instance!.UiMapId == 351);
        var missing = new List<int>();
        var empty = new List<int>();
        foreach (var map in atlas.Maps)
        {
            var id = map.Instance?.UiMapId ?? map.Id;
            using var image = RetailMapImage.IndexedBackground(atlas, map);
            if (image == null)
            {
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
        int[] unlinked = [997,1009,1158,1343,1515,1523,1611,1614,1615,1616,1617,1643,1656,1658,
            1659,1661,1705,1715,1720,1724,1728,1762,2026,2063,2107,2252,2275,2668];
        Assert.Equal(phased, atlas.PhasedBaseArt.Keys.Order());
        Assert.All(phased, id => Assert.Null(atlas.Artwork(id)));
        Assert.Equal(unlinked, missing.Order());
        int[] filler = [1716,1834,1835,1837,1839,1841,1842,1844,1848,1849,1858,1859,1861,1863,
            1864,1865,1880,1881,1887,1889,1891,1894,1895,1896,1899,1900,1901,1909,1910,1914,2009,2010,2011,2012];
        Assert.Equal(filler, empty.Order());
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
