using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class QuestChainUpdateTests
{
    const string Retail = "Retail/12.1.7/71586";
    const string Forever = "Forever/1.60.1/71542";
    sealed class Feed : HttpMessageHandler
    {
        public int Calls;
        public string Version = "2.40.0";
        public byte[] Bytes = Archive("2.40.0");
        public bool WrongHash, BadRedirect;
        public string? Metadata;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            var address = request.RequestUri!.AbsoluteUri;
            var digest = WrongHash ? new string('A',64) : Convert.ToHexString(SHA256.HashData(Bytes));
            var revision = new QuestChainUpdates.Release(true,Version,Bytes.Length,digest,0);
            var json = Metadata ?? JsonSerializer.Serialize(new { tag_name = "v"+Version, draft=false, prerelease=false,
                assets = new[] {new {name="EverythingQuests-v"+Version+".zip",size=Bytes.Length,digest="sha256:"+digest,browser_download_url=revision.Url}} });
            var response = new HttpResponseMessage(HttpStatusCode.OK) {RequestMessage=request};
            if (address == QuestChainUpdates.RetailFeed || address == QuestChainUpdates.ForeverFeed)
                response.Content = new StringContent(json);
            else if (BadRedirect)
            {
                response.StatusCode = HttpStatusCode.Found;
                response.Headers.Location = new Uri("https://example.com/archive.zip");
            }
            else response.Content = new ByteArrayContent(Bytes);
            return Task.FromResult(response);
        }
    }

    static byte[] Archive(string version, string client = "120107")
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            void Add(string name, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry("EverythingQuests/" + name).Open());
                writer.Write(text);
            }
            Add("EverythingQuests.toc", $"## Interface: {client}\n## Version: {version}\n");
            int id = 1;
            foreach (var suffix in new[] {"","_Campaign","_Eversong","_Zulaman","_Harandar","_Voidstorm","_Revelations"})
            {
                var table = new StringBuilder();
                for (int line = 0; line < 10; line++)
                {
                    table.AppendLine($"ns.CHAINGUIDE_OVERLAYS[{id}] = {{").AppendLine("layout = {");
                    for (int i=0;i<8;i++) table.AppendLine($"[{id+i}] = {{ x = 1, y = 0 }},");
                    table.AppendLine("},").AppendLine("connections = {");
                    for (int i=1;i<8;i++) table.AppendLine($"[{id+i}] = {{ {id+i-1} }},");
                    table.AppendLine("},").AppendLine("}");
                    id+=8;
                }
                Add("Data/QuestChains/_Overlays"+suffix+".lua",table.ToString());
            }
        }
        return buffer.ToArray();
    }

    [Fact]
    public async Task InitialRevisionInstallsOnceThenUpgradesAndFallsBackWithoutTouchingLocalFiles()
    {
        var temp=Directory.CreateTempSubdirectory("quest-generation-");
        try
        {
            var service=new QuestChainUpdates(temp.FullName);
            var feed=new Feed();
            using var http=new HttpClient(feed);
            var manual=Path.Combine(temp.FullName,RetailQuestChains.FileName);
            File.WriteAllText(manual,"user");
            Assert.True(await service.CheckAsync(http,Retail,default));
            Assert.Equal(1,feed.Calls);
            Assert.False(service.Available(Forever));
            await service.FetchAsync(http,Retail,()=>true,default);
            Assert.False(await service.CheckAsync(http,Retail,default));
            Assert.Equal(3,feed.Calls);
            var state=RetailTests.State();
            state.Sections["character"].Data!["faction"]="Alliance";
            var store=new SqliteKnowledgeStore(temp.FullName);
            Assert.Equal(560,store.ReadQuestLeads(state,101).Count);
            feed.Version="2.41.0"; feed.Bytes=Archive(feed.Version);
            Assert.True(await service.CheckAsync(http,Retail,default));
            await service.FetchAsync(http,Retail,()=>true,default);
            var current=QuestChainUpdates.Load(temp.FullName,true,"current")!.Value.Revision;
            Assert.Equal("2.41.0",current.Version);
            Assert.Equal("2.40.0",QuestChainUpdates.Load(temp.FullName,true,"previous")!.Value.Revision.Version);
            var proof=store.ReadQuestLeads(state,101).First().Provenance;
            Assert.Equal(current.Digest,Assert.Single(proof.Sources!).Sha256);
            Assert.Equal(current.RetrievedAt,proof.RetrievedAt);
            File.WriteAllText(Path.Combine(temp.FullName,"QuestChains","Retail",current.Digest+".zip"),"broken");
            Assert.EndsWith("2.40.0",store.ReadQuestLeads(state,101).First().Provenance.SourceRevision);
            Assert.Equal("user",File.ReadAllText(manual));
            Assert.Null(QuestChainUpdates.Load(temp.FullName,false,"current"));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public async Task FailedChecksSwitchCancellationAndInvalidDownloadsNeverActivateOrRetry()
    {
        var temp=Directory.CreateTempSubdirectory("quest-failure-");
        try
        {
            var service=new QuestChainUpdates(temp.FullName);
            var feed=new Feed();
            using var http=new HttpClient(feed);
            Assert.False(await service.CheckAsync(http,"Retail/12.1.5/69952",default));
            Assert.Equal(0,feed.Calls);
            Assert.True(await service.CheckAsync(http,Retail,default));
            await service.FetchAsync(http,Retail,()=>false,default);
            Assert.Equal(1,feed.Calls);
            Assert.True(await service.CheckAsync(http,Retail,default));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.FetchAsync(http,Retail,()=>true,new CancellationToken(true)));
            foreach (var failure in new[] {"hash","redirect","client"})
            {
                feed.WrongHash=failure=="hash";feed.BadRedirect=failure=="redirect";
                if(failure=="client")feed.Bytes=Archive(feed.Version,"16001");
                Assert.True(await service.CheckAsync(http,Retail,default));
                await Assert.ThrowsAsync<InvalidDataException>(()=>service.FetchAsync(http,Retail,()=>true,default));
                var calls=feed.Calls;
                await service.FetchAsync(http,Retail,()=>true,default);
                Assert.Equal(calls,feed.Calls);
                Assert.Null(QuestChainUpdates.Load(temp.FullName,true,"current"));
            }
            feed.Metadata="{}";
            Assert.False(await service.CheckAsync(http,Retail,default));
            Assert.False(service.Available(Retail));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public async Task ForeverMetadataRequiresTheCorrectProjectFileAndClient()
    {
        const string data="""
            {"id":1885474,"download":{"id":10585054,"url":"https://www.curseforge.com/wow/addons/forever-quest-chains/files/10585054","name":"ForeverQuestChains-1.1.0.zip","type":"release","versions":["1.60.1"],"filesize":584432}}
            """;
        var service=new QuestChainUpdates(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")));
        var feed=new Feed{Metadata=data};
        using var http=new HttpClient(feed);
        Assert.True(await service.CheckAsync(http,Forever,default));
        foreach (var field in new[] {"1885474","1.60.1","release","ForeverQuestChains","10585054"})
        {
            feed.Metadata=data.Replace(field,"0");
            Assert.False(await service.CheckAsync(http,Forever,default));
            Assert.False(service.Available(Forever));
        }
    }

    [Fact]
    public async Task OptionalPublisherSmokeChecksBothLiveFeedsAndActivatedData()
    {
        if(Environment.GetEnvironmentVariable("AAC_TEST_QUEST_FEEDS")!="1")return;
        var temp=Directory.CreateTempSubdirectory("quest-feeds-");
        try
        {
            var service=new QuestChainUpdates(temp.FullName);
            foreach(var retail in new[]{false,true})
            {
                var key=retail?Retail:Forever;
                Assert.True(await service.CheckAsync(key,default),service.Status(key));
                await service.FetchAsync(key,()=>true,default);
                Assert.NotNull(QuestChainUpdates.Load(temp.FullName,retail,"current"));
                var state=RetailTests.State(retail);
                state.Sections["character"].Data!["faction"]="Alliance";
                var rows=new SqliteKnowledgeStore(temp.FullName).ReadQuestLeads(state,101);
                Assert.NotEmpty(rows);
                Assert.All(rows,r=>Assert.Equal(retail?"Retail":"Forever",r.Provenance.SourceEdition));
                Assert.False(await service.CheckAsync(key,default));
                Assert.Contains("Current",service.Status(key));
            }
        }
        finally { temp.Delete(true); }
    }
}
