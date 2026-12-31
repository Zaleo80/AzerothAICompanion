namespace AzerothAICompanion.Tests;

public sealed class CollectorPanelTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyStandaloneCollectorExplainsSetupOnFirstCharacterLogin(bool bundled)
    {
        var lua = AddonTests.Runtime();
        lua.Globals["bundled"] = bundled;
        lua.DoString("""
            SlashCmdList={}
            if bundled then A.installedByCompanion=true end
            function CreateFrame()
                rootFrame={RegisterEvent=function()end,SetScript=function(self,key,fn) self[key]=fn end}
                return rootFrame
            end
            function UnitGUID() return "fixture" end
            function time() return 1000 end
            """);
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(TestRepository.Root,
            "addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            local hints=0
            A.Print=function(message)
                if message:find("/ai for download instructions",1,true) then hints=hints+1 end
            end
            rootFrame.OnEvent(rootFrame,"PLAYER_LOGIN")
            rootFrame.OnEvent(rootFrame,"PLAYER_LOGIN")
            assert(hints==(bundled and 0 or 1))
            """);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void SettingsShareCollectorActionsAndPreserveCharacterChoices(bool modern, bool bundled)
    {
        var lua=AddonTests.Runtime();
        lua.Globals["modern"]=modern;
        lua.Globals["bundled"]=bundled;
        lua.DoString("""
            if bundled then A.installedByCompanion=true end
            SlashCmdList={}
            checks={}
            buttons={}
            local function noop() end
            function CreateFrame(kind,name,parent)
                local item={RegisterEvent=noop,SetPoint=noop,SetSize=noop,SetHitRectInsets=noop,
                    SetOrientation=noop,SetMinMaxValues=noop,SetThumbTexture=noop,SetColorTexture=noop,
                    SetButtonState=noop,Hide=noop}
                function item:SetScript(key,fn) self[key]=fn end
                function item:SetAutoFocus(value) self.autoFocus=value end
                function item:SetCursorPosition(value) self.cursor=value end
                function item:HighlightText(start,finish) self.selected=finish==nil end
                function item:ClearFocus() self:OnEditFocusLost() end
                function item:SetText(value)
                    self.text=value
                    if kind=="Button" then buttons[value]=self end
                end
                function item:SetEnabled(value) self.enabled=value end
                function item:Enable() self.enabled=true end
                function item:Disable() self.enabled=false end
                function item:SetChecked(value) self.checked=value end
                function item:GetChecked() return self.checked end
                function item:SetValue(value)
                    self.value=value
                    self:OnValueChanged(value)
                end
                function item:CreateFontString() return CreateFrame("Font") end
                function item:CreateTexture() return CreateFrame("Texture") end
                function item:GetThumbTexture() return self end
                if kind=="CheckButton" then table.insert(checks,item) end
                if kind=="Slider" then slider=item end
                if kind=="EditBox" then link=item end
                return item
            end
            if modern then
                WOW_PROJECT_MAINLINE=1; WOW_PROJECT_ID=1
                Settings={
                    RegisterCanvasLayoutCategory=function(p,name)
                        assert(name=="AzerothAICompanion")
                        return {panel=p}
                    end,
                    RegisterAddOnCategory=function(category) panel=category.panel end
                }
            else
                InterfaceOptions_AddCategory=function(p) panel=p end
            end
            """);
        foreach(var file in new[]{"VisualLocation.lua","CollectorCore.lua"})
            lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector",file)));
        lua.DoString("""
            local exports,reloads=0,0
            A.ExportObservation=function() exports=exports+1 end
            ReloadUI=function() reloads=reloads+1 end
            panel:OnShow()
            assert(not checks[1].enabled and not slider and not buttons.Unlock.enabled)
            local first={collectContext=false,visualLocationEnabled=true,visualUpdatesPerSecond=4,
                stripePosition=.4,legacyDisplay=true,collectorEvents={}}
            A.state=first
            panel:OnShow()
            assert(#checks==3 and not checks[1].checked and checks[2].checked and checks[3].checked)
            assert(exports==0 and reloads==0 and first.stripePosition==.4 and not buttons.Top.enabled)
            assert(not buttons["Refresh data"].enabled)
            if bundled then
                assert(not link)
            else
                local url="https://github.com/Zaleo80/AzerothAICompanion"
                assert(link.text==url and link.autoFocus==false and link.cursor==0)
                link:OnMouseUp()
                assert(link.selected)
                link.text="changed"
                link:OnTextChanged(true)
                assert(link.text==url and link.selected)
                link:OnEscapePressed()
                assert(not link.selected and link.cursor==0 and exports==0 and reloads==0)
            end
            local function toggle(i)
                checks[i].checked=not checks[i].checked
                checks[i]:OnClick()
            end
            toggle(1)
            assert(first.collectContext and exports==1)
            assert(buttons.Unlock.enabled and not buttons.Left.enabled)
            buttons["Refresh data"]:OnClick()
            assert(exports==2)
            toggle(2)
            assert(not first.visualLocationEnabled)
            toggle(3)
            assert(not first.legacyDisplay and not buttons.Unlock.enabled)
            toggle(2)
            assert(buttons.Left.enabled and not buttons.Unlock.enabled)
            buttons.Left:OnClick()
            buttons["+16"]:OnClick()
            assert(first.stripeEdge=="left" and first.stripeOffset==16)
            buttons.Bottom:OnClick()
            assert(first.stripePosition==1)
            buttons["Reset stripe"]:OnClick()
            assert(first.stripePosition==0 and first.stripeOffset==0)
            assert(first.stripeEdge=="left" and first.stripeSize==2)
            toggle(2)
            buttons["5"]:OnClick()
            assert(first.visualUpdatesPerSecond==5)
            SlashCmdList.AZEROTHAICOMPANION("fps:3")
            panel:OnUpdate(1)
            assert(first.visualUpdatesPerSecond==3 and buttons["5"].text=="5")
            buttons["Reload UI"]:OnClick()
            assert(reloads==1 and exports==2)
            toggle(1)
            assert(not first.collectContext)
            A.state={collectContext=true,visualLocationEnabled=true,collectorEvents={}}
            panel:OnShow()
            assert(checks[1].checked and checks[2].checked and not checks[3].checked)
            assert(A.state.stripePosition==nil and exports==2 and reloads==1)
            assert(not first.collectContext and not first.visualLocationEnabled)
            """);
    }
}
