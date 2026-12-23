using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class FishingCatalogueForm : Form
{
    private sealed record Row(int? MapId,string Zone,string Spot,string Catch,int Count,int Total,string Kind);
    private readonly List<Row> rows=[];
    internal readonly TextBox Search=new(){Dock=DockStyle.Top,PlaceholderText="Search fish, zone or named spot"};
    private readonly DataGridView table=new(){Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
        SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,AutoGenerateColumns=false,RowHeadersVisible=false};
    internal FishingCatalogueForm(int? mapId,Action<int> showMap,bool retail=false)
    {
        Text="Fishing catch references";Size=new(1000,620);StartPosition=FormStartPosition.CenterParent;
        var catalogue=retail?RetailAtlas.For(null).Fishing:FishingReferences.Current;
        if(catalogue is not null)rows=catalogue.Spots.SelectMany(spot=>spot.Catches.Select(item=>new Row(spot.MapId,spot.Zone,spot.Name,item.Name,item.Count,spot.Total,spot.WaterKind))).ToList();
        foreach(var (name,title,width) in new[]{("Zone","Map",155),("Spot","Named spot",165),("Catch","Catch",220),("Count","Recorded",75),("Total","Spot sample",90),("Kind","Water type",100)})
            table.Columns.Add(new DataGridViewTextBoxColumn{DataPropertyName=name,HeaderText=title,Width=width});
        var open=new Button{Text="Open selected map",Dock=DockStyle.Bottom,Height=34};
        void Open(){if(table.CurrentRow?.DataBoundItem is Row {MapId:{} id})showMap(id);}
        open.Click+=(_,_)=>Open();table.CellDoubleClick+=(_,_)=>Open();
        var note=new Label{Dock=DockStyle.Bottom,Height=90,Padding=new(8),Text=retail && catalogue is null?"Retail samples unavailable. For optional zone and pool data open View → Map → Retail gathering and fishing.":catalogue is null
            ?"No fishing catalogue fetched. Open Help → About → External updates, then Check / Fetch Fishing catch catalogue."
            :$"The Salty Bobber · published {catalogue.PublishedDate} · {catalogue.Total} community catches. Publisher build unspecified.\nCounts describe partial samples, not guaranteed rates or the best catch for your skill. Pool types and coordinates are not supplied; named spots are not plotted at invented positions. Missing rows do not mean a fish cannot be caught there.\nSelect a row to open its sourced map; use search to compare spots for a fish."};
        var source=new LinkLabel{Text="The Salty Bobber · source and methodology",Dock=DockStyle.Bottom,Height=26};
        source.LinkClicked+=(_,_)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(retail?"https://thesaltybobber.com/retail/where-to-fish/":FishingReferences.GuideUrl){UseShellExecute=true});
        Search.TextChanged+=(_,_)=>RefreshRows();
        if(mapId is {} current)Search.Text=(retail ? RetailAtlas.For(null).World : MapCatalog.WorldMaps).FirstOrDefault(map=>map.Id==current)?.Name??"";
        Controls.Add(table);Controls.Add(Search);Controls.Add(open);Controls.Add(source);Controls.Add(note);WowTheme.Apply(this);RefreshRows();
    }
    private void RefreshRows()=>table.DataSource=rows.Where(row=>string.Join(" ",row.Zone,row.Spot,row.Catch).Contains(Search.Text,StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(row=>(double)row.Count/row.Total).ThenByDescending(row=>row.Total).ThenBy(row=>row.Zone).ToList();
}
