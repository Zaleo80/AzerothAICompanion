using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class FishingCatalogueForm : Form
{
    internal sealed record Row(int? MapId,string Zone,string Spot,string Catch,int? Count,int? Total,string Kind,
        string Source,double? ReportedPercent=null);
    internal static List<Row> References(FishingReferenceCatalogue? catalogue,IEnumerable<RetailMaterials.Entry> materials)
    {
        var result = new List<Row>();
        if (catalogue != null)
            foreach (var spot in catalogue.Spots)
                foreach (var item in spot.Catches)
                    result.Add(new(spot.MapId,spot.Zone,spot.Name,item.Name,item.Count,spot.Total,spot.WaterKind,"The Salty Bobber"));
        foreach (var entry in materials.Where(e=>e.Kind=="Fishing"))
            result.Add(new(entry.MapId,entry.Zone,entry.Location,entry.Item,null,null,
                entry.ObjectId.HasValue ? "Object" : "Zone","MatFinder",entry.ReportedPercent));
        return result;
    }
    private readonly List<Row> rows;
    internal readonly TextBox Search=new(){Dock=DockStyle.Top,PlaceholderText="Search fish, zone or named spot"};
    private readonly DataGridView table=new(){Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
        SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,AutoGenerateColumns=false,RowHeadersVisible=false};
    internal FishingCatalogueForm(int? mapId,Action<int> showMap,CharacterState? state=null,string directory="")
    {
        Text="Fishing catch references";Size=new(1000,620);StartPosition=FormStartPosition.CenterParent;
        var retail=GameProduct.Retail(state);
        var atlas = retail ? RetailAtlas.For(state) : null;
        var catalogue = FishingReferences.For(state);
        var references = atlas == null || atlas.SourceClient!=SqliteKnowledgeStore.ClientKey(state!) ? []
            : RetailMaterials.Load(directory,atlas).Where(e=>e.Kind=="Fishing").ToList();
        rows = References(catalogue,references);
        foreach(var (name,title,width) in new[]{("Zone","Map",145),("Spot","Named spot",155),("Catch","Catch",185),("Count","Recorded",75),("Total","Spot sample",90),("Kind","Water type",90),("ReportedPercent","Reported %",85),("Source","Source",120)})
            table.Columns.Add(new DataGridViewTextBoxColumn{DataPropertyName=name,HeaderText=title,Width=width});
        table.Columns[6].Visible = table.Columns[7].Visible = references.Count>0;
        var open=new Button{Text="Open selected map",Dock=DockStyle.Bottom,Height=34};
        void Open(){if(table.CurrentRow?.DataBoundItem is Row {MapId:{} id})showMap(id);}
        table.CurrentCellChanged+=(_,_)=>open.Enabled=table.CurrentRow?.DataBoundItem is Row {MapId:not null};
        open.Click+=(_,_)=>Open();table.CellDoubleClick+=(_,_)=>Open();
        var note=new Label{Dock=DockStyle.Bottom,Height=90,Padding=new(8),Text=retail && catalogue is null?"Retail samples unavailable. For optional zone and pool data open View → Map → Retail gathering, fishing and vendors.":catalogue is null
            ?"No fishing catalogue fetched. Open Help → About → External updates, then Check / Fetch Fishing catch catalogue."
            :$"The Salty Bobber · published {catalogue.PublishedDate} · {catalogue.Total} community catches. Publisher build unspecified.\nCounts describe partial samples, not guaranteed rates or the best catch for your skill. Pool types and coordinates are not supplied; named spots are not plotted at invented positions. Missing rows do not mean a fish cannot be caught there.\nSelect a row to open its sourced map; use search to compare spots for a fish."};
        Controls.Add(table);
        Controls.Add(Search);
        Controls.Add(open);
        if (references.Count>0)
        {
            note.Text = (catalogue == null ? "No measured catch samples." :
                $"The Salty Bobber · {catalogue.PublishedDate} · {catalogue.Total} recorded catches.") +
                "\nMatFinder / Wowhead · Retail 12.1.7 · exact build and sample sizes unknown. Reported percentages are separate from recorded samples. Only mapped rows can open a zone.";
            var imported = new LinkLabel { Text="MatFinder · zone and pool references",Dock=DockStyle.Bottom,Height=26 };
            imported.LinkClicked+=(_,_)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(RetailMaterials.Source){UseShellExecute=true});
            Controls.Add(imported);
        }
        var source=new LinkLabel{Text="The Salty Bobber · source and methodology",Dock=DockStyle.Bottom,Height=26};
        source.LinkClicked+=(_,_)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(retail?"https://thesaltybobber.com/retail/where-to-fish/":FishingReferences.GuideUrl){UseShellExecute=true});
        Search.TextChanged+=(_,_)=>RefreshRows();
        if(mapId is {} current)Search.Text=(atlas?.World ?? MapCatalog.WorldMaps).FirstOrDefault(map=>map.Id==current)?.Name??"";
        Controls.Add(source);Controls.Add(note);WowTheme.Apply(this);RefreshRows();
    }
    private void RefreshRows()=>table.DataSource=rows.Where(row=>string.Join(" ",row.Zone,row.Spot,row.Catch).Contains(Search.Text,StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(row=>(double?)row.Count/row.Total).ThenByDescending(row=>row.Total).ThenBy(row=>row.Zone).ToList();
}
