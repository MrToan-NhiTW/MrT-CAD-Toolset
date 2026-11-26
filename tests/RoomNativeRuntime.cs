using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using MedGas2024.Core;
using MedGas2024.Engine;
[assembly:CommandClass(typeof(RoomNativeRuntime))]
public static class RoomNativeRuntime
{
    static void Check(bool ok,string text){if(!ok)throw new System.Exception(text);}
    static void BlockRoundTrip(Database db,ObjectId managedText)
    {
        ObjectId firstAttr=ObjectId.Null;
        const string source="ROOM_SOURCE_TEST";
        using(var tr=db.TransactionManager.StartTransaction())
        {
            var layers=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForWrite);
            var layer=new LayerTableRecord{Name=source};layers.Add(layer);tr.AddNewlyCreatedDBObject(layer,true);
            var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
            var inner=new BlockTableRecord{Name="ROOM_INNER_TEST"};table.Add(inner);tr.AddNewlyCreatedDBObject(inner,true);
            var text=new DBText{TextString="Phòng chung",Position=new Point3d(2,3,0),Height=2};
            inner.AppendEntity(text);tr.AddNewlyCreatedDBObject(text,true);
            var outer=new BlockTableRecord{Name="ROOM_OUTER_TEST"};table.Add(outer);tr.AddNewlyCreatedDBObject(outer,true);
            var nested=new BlockReference(new Point3d(5,0,0),inner.ObjectId);outer.AppendEntity(nested);tr.AddNewlyCreatedDBObject(nested,true);
            var def=new AttributeDefinition{Tag="ROOM",TextString="Room",Position=Point3d.Origin,Height=2};
            outer.AppendEntity(def);tr.AddNewlyCreatedDBObject(def,true);
            var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
            for(int i=0;i<2;i++){
                var br=new BlockReference(new Point3d(100*i,10,0),outer.ObjectId){LayerId=layer.ObjectId};
                space.AppendEntity(br);tr.AddNewlyCreatedDBObject(br,true);
                var attr=new AttributeReference();attr.SetAttributeFromBlock(def,br.BlockTransform);attr.TextString=i==0?"Trực A":"Trực B";
                br.AttributeCollection.AppendAttribute(attr);tr.AddNewlyCreatedDBObject(attr,true);
                if(i==0)firstAttr=attr.ObjectId;
            }
            tr.Commit();
        }
        var catalog=RoomCatalog.Build(new[]{new RoomEntry{Id="001",OldName="Trực A",NewName="Phòng bác sĩ"}});
        var hits=RoomNameMatcher.Match(RoomService.ScanNames(db,db.CurrentSpaceId,source),catalog,true);
        var shared=hits.Where(h=>h.Text=="Phòng chung").ToList();
        Check(shared.Count==2&&shared.Select(h=>h.Address).Distinct().Count()==2&&shared.All(h=>h.Shared&&!h.Ready),"Two nested instances have distinct placement addresses");
        Check(shared.Select(h=>new Point3d(2,3,0).TransformBy(h.ToWorld).X).OrderBy(x=>x).SequenceEqual(new[]{7d,107d}),"Nested positions include both INSERT transforms");
        var choice=hits.Single(h=>h.Ready);
        Check(choice.Id==firstAttr&&choice.Layer==source,"Layer 0 attribute inherits the insertion layer");
        RoomService.Adopt(db,db.CurrentSpaceId,new[]{choice},true,RoomCatalog.DefaultLayer,RoomCatalog.DefaultStyle);
        var tracked=RoomService.Place(db,new RoomEntry{Id="RT-007",OldName="Phòng gốc",NewName="Tên đang hiển thị"},
            new Point3d(4,6,0),Vector3d.ZAxis,Vector3d.XAxis,25,true);
        var file=Path.Combine(Path.GetTempPath(),"MrT-room-"+Guid.NewGuid().ToString("N")+".dwg");
        try{
            db.SaveAs(file,DwgVersion.Current);
            using(var reopened=new Database(false,true)){
                reopened.ReadDwgFile(file,FileOpenMode.OpenForReadAndAllShare,true,null);reopened.CloseInput(true);
                var attr=reopened.GetObjectId(false,firstAttr.Handle,0);
                var id=reopened.GetObjectId(false,managedText.Handle,0);
                var room=RoomService.ReadTag(reopened,id);
                Check(room.Id=="PHÒNG KHÁM"&&room.Original=="PHÒNG KHÁM","MTEXT original ID survives save and reopen");
                var tag=RoomService.ReadTag(reopened,attr);
                Check(tag.Id=="001"&&tag.Original=="Trực A"&&tag.NewName=="Phòng bác sĩ","Instance attribute retains original ID and names after reopen");
                var updated=RoomCatalog.Build(new[]{new RoomEntry{Id="RT-007",OldName="Tên cũ đã sửa",NewName="Tên mới từ Excel"}});
                var mt=reopened.GetObjectId(false,tracked.Handle,0);
                var pending=RoomService.Inspect(reopened,updated,true);
                Check(pending.Rows.Single(h=>h.Id==mt).Ready,"Find reopened MTEXT by ID independently of its current display");
                RoomService.Apply(reopened,pending);
                using(var tr=reopened.TransactionManager.StartOpenCloseTransaction())
                    Check(((MText)tr.GetObject(mt,OpenMode.ForRead)).Text=="Tên mới từ Excel","Reopened MTEXT follows a revised Excel row");
                Check(RoomService.ReadTag(reopened,mt).Original=="Phòng gốc","Original name survives subsequent Excel updates");
                var plan=RoomService.Inspect(reopened,catalog,false);
                Check(plan.Rows.Single(h=>h.Id==attr).Ready,"Reopened instance is found by its stored ID");
                RoomService.Apply(reopened,plan);
                using(var tr=reopened.TransactionManager.StartOpenCloseTransaction())
                    Check(((AttributeReference)tr.GetObject(attr,OpenMode.ForRead)).TextString=="Trực A","Switch updates the reopened instance");
            }
        }finally{if(File.Exists(file))File.Delete(file);}
    }
    static bool Near(Point3d a,Point3d b){return a.DistanceTo(b)<1e-6;}
    static Point3d Center(Entity e){var x=e.GeometricExtents;return x.MinPoint+(x.MaxPoint-x.MinPoint)*0.5;}
    // Issue #6 acceptance: 510 in a nested block (outer insert rotated 90°, scale 2),
    // 520 in a block inserted twice (0° and 45°), Excel 510→610 and 520→620.
    static void BlockLabels(Database db,List<string> output)
    {
        const string source="ROOM_OLD_LABEL";
        ObjectId t510,t520,outer,nested,twiceA,twiceB;
        using(var tr=db.TransactionManager.StartTransaction())
        {
            var layers=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForWrite);
            var layer=new LayerTableRecord{Name=source};layers.Add(layer);tr.AddNewlyCreatedDBObject(layer,true);
            var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
            var inner=new BlockTableRecord{Name="LBL_INNER"};table.Add(inner);tr.AddNewlyCreatedDBObject(inner,true);
            var a=new DBText{TextString="510",Position=new Point3d(2,3,0),Height=2,LayerId=layer.ObjectId};inner.AppendEntity(a);tr.AddNewlyCreatedDBObject(a,true);t510=a.ObjectId;
            var outerDef=new BlockTableRecord{Name="LBL_OUTER"};table.Add(outerDef);tr.AddNewlyCreatedDBObject(outerDef,true);
            var n=new BlockReference(new Point3d(5,0,0),inner.ObjectId);outerDef.AppendEntity(n);tr.AddNewlyCreatedDBObject(n,true);nested=n.ObjectId;
            var twice=new BlockTableRecord{Name="LBL_TWICE"};table.Add(twice);tr.AddNewlyCreatedDBObject(twice,true);
            var b=new DBText{TextString="520",Position=new Point3d(1,1,0),Height=3,Rotation=0.25,LayerId=layer.ObjectId};twice.AppendEntity(b);tr.AddNewlyCreatedDBObject(b,true);t520=b.ObjectId;
            var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
            var o=new BlockReference(new Point3d(1000,500,0),outerDef.ObjectId){Rotation=Math.PI/2,ScaleFactors=new Scale3d(2)};space.AppendEntity(o);tr.AddNewlyCreatedDBObject(o,true);outer=o.ObjectId;
            var i1=new BlockReference(new Point3d(2000,0,0),twice.ObjectId);space.AppendEntity(i1);tr.AddNewlyCreatedDBObject(i1,true);twiceA=i1.ObjectId;
            var i2=new BlockReference(new Point3d(3000,0,0),twice.ObjectId){Rotation=Math.PI/4};space.AppendEntity(i2);tr.AddNewlyCreatedDBObject(i2,true);twiceB=i2.ObjectId;
            tr.Commit();
        }
        Point3d expect510,expectA,expectB;Matrix3d m510,mA,mB;
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            Func<ObjectId,BlockReference> br=id=>(BlockReference)tr.GetObject(id,OpenMode.ForRead);
            m510=br(outer).BlockTransform*br(nested).BlockTransform;mA=br(twiceA).BlockTransform;mB=br(twiceB).BlockTransform;
            expect510=Center((Entity)tr.GetObject(t510,OpenMode.ForRead)).TransformBy(m510);
            var c520=Center((Entity)tr.GetObject(t520,OpenMode.ForRead));expectA=c520.TransformBy(mA);expectB=c520.TransformBy(mB);
        }
        var catalog=RoomCatalog.Build(new[]{new RoomEntry{Id="510",OldName="510",NewName="610"},new RoomEntry{Id="520",OldName="520",NewName="620"}});
        Func<RoomMatchOptions,List<RoomHit>> match=o=>RoomNameMatcher.Match(RoomService.ScanNames(db,db.CurrentSpaceId,source),catalog,true,o);
        var labels=new RoomMatchOptions{CreateLabels=true};var all=new RoomMatchOptions{CreateLabels=true,AllowRepeats=true};
        var first=match(labels);
        var h510=first.Single(h=>h.Text=="510");
        Check(h510.Ready&&h510.NeedsLabel&&h510.Action==RoomNameMatcher.ActionLabel&&h510.Entry.NewName=="610","Nested 510 is ready to get its own label (preview 510 → 610)");
        Check(first.Where(h=>h.Text=="520").All(h=>!h.Ready&&h.Status.StartsWith("2 vị trí")),"520 in two inserts asks for a choice");
        var ready=match(all).Where(h=>h.Ready).ToList();
        Check(ready.Count==3,"Apply-all makes 3 labels ready");
        var done=RoomService.ApplyMatches(db,db.CurrentSpaceId,ready,true,RoomCatalog.DefaultLayer,RoomCatalog.DefaultStyle,true,null);
        Check(done.Labels==3&&done.Adopted==0,"Three labels created in one transaction");
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var l510=(MText)tr.GetObject(ready.Single(h=>h.Text=="510").Label,OpenMode.ForRead);
            Check(Near(l510.Location,expect510)&&l510.Text=="610"&&Math.Abs(l510.TextHeight-4)<1e-9&&l510.Direction.IsEqualTo(Vector3d.YAxis,new Tolerance(1e-9,1e-9))
                &&l510.Layer==RoomCatalog.DefaultLayer&&l510.BackgroundFill,"510 label sits at the nested WCS centre, scaled ×2 and turned 90°");
            var placed=ready.Where(h=>h.Text=="520").Select(h=>(MText)tr.GetObject(h.Label,OpenMode.ForRead)).ToList();
            Check(placed.Any(m=>Near(m.Location,expectA))&&placed.Any(m=>Near(m.Location,expectB)),"Each insert of 520 keeps its own position");
            var turned=placed.Single(m=>Near(m.Location,expectB));
            Check(Math.Abs(turned.Rotation-(0.25+Math.PI/4))<1e-9&&Math.Abs(turned.TextHeight-3)<1e-9,"Label follows the insert rotation plus the text rotation");
            var tag=RoomService.ReadTag(db,l510.ObjectId);
            Check(tag.Id=="510"&&tag.NewName=="610"&&tag.Source==ready.Single(h=>h.Text=="510").Address,"Label carries MRT_ROOM_V1 with the ID and the block text address");
        }
        Check(!match(all).Any(h=>h.Ready)&&!match(labels).Any(h=>h.Ready),"Running again creates no duplicate labels");
        var file=Path.Combine(Path.GetTempPath(),"MrT-room-labels-"+Guid.NewGuid().ToString("N")+".dwg");
        var ids=ready.Select(h=>h.Label.Handle).ToList();
        try
        {
            db.SaveAs(file,DwgVersion.Current);
            using(var reopened=new Database(false,true))
            {
                reopened.ReadDwgFile(file,FileOpenMode.OpenForReadAndAllShare,true,null);reopened.CloseInput(true);
                Check(!RoomNameMatcher.Match(RoomService.ScanNames(reopened,reopened.CurrentSpaceId,source),catalog,true,all).Any(h=>h.Ready),"After reopening, a rerun still creates no duplicates");
                var revised=RoomCatalog.Build(new[]{new RoomEntry{Id="510",OldName="510",NewName="611"},new RoomEntry{Id="520",OldName="520",NewName="620"}});
                var plan=RoomService.Inspect(reopened,revised,true);
                var mine=plan.Rows.Where(r=>ids.Contains(r.Id.Handle)).ToList();
                Check(mine.Count==3&&mine.All(r=>r.Ready),"Update finds all three labels by ID after reopening");
                RoomService.Apply(reopened,plan);
                var id510=reopened.GetObjectId(false,ready.Single(h=>h.Text=="510").Label.Handle,0);
                using(var tr=reopened.TransactionManager.StartOpenCloseTransaction())
                    Check(((MText)tr.GetObject(id510,OpenMode.ForRead)).Text=="611","Revised Excel row updates the reopened label");
                var back=RoomService.Inspect(reopened,revised,false);RoomService.Apply(reopened,back);
                using(var tr=reopened.TransactionManager.StartOpenCloseTransaction())
                    Check(((MText)tr.GetObject(id510,OpenMode.ForRead)).Text=="510","Label switches back to the old name");
            }
        }
        finally{if(File.Exists(file))File.Delete(file);}
        // Turning the source layer off is part of the same apply.
        using(var tr=db.TransactionManager.StartTransaction())
        {
            var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
            var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
            var o=new BlockReference(new Point3d(5000,0,0),table["LBL_OUTER"]);space.AppendEntity(o);tr.AddNewlyCreatedDBObject(o,true);tr.Commit();
        }
        var extra=RoomNameMatcher.Match(RoomService.ScanNames(db,db.CurrentSpaceId,source),catalog,true,all).Where(h=>h.Ready).ToList();
        Check(extra.Count==1&&extra[0].Text=="510","A new insert of the same block gets only its own label");
        var hid=RoomService.ApplyMatches(db,db.CurrentSpaceId,extra,true,RoomCatalog.NewLayer,RoomCatalog.DefaultStyle,false,source);
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var table=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
            Check(hid.HiddenLayer==source&&((LayerTableRecord)tr.GetObject(table[source],OpenMode.ForRead)).IsOff,"Old text layer is turned off only when asked");
            Check(((Entity)tr.GetObject(extra[0].Label,OpenMode.ForRead)).Layer==RoomCatalog.NewLayer&&!((LayerTableRecord)tr.GetObject(table[RoomCatalog.NewLayer],OpenMode.ForRead)).IsOff,"The separate new-name layer is created and stays visible");
        }
        output.Add("PASS: block labels — nested/rotated/scaled positions, repeats, no duplicates, reopen, update, switch, hide layer.");
    }
    static Dictionary<string,string> Attributes(Transaction tr,BlockReference br)
    {
        var d=new Dictionary<string,string>();
        foreach(ObjectId id in br.AttributeCollection){var a=(AttributeReference)tr.GetObject(id,OpenMode.ForRead);d[a.Tag]=a.IsMTextAttribute?a.MTextAttribute.Text:a.TextString;}
        return d;
    }
    static List<BlockReference> RoomBlocks(Transaction tr,Database db)
    {
        var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForRead);
        return space.Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead) as BlockReference).Where(b=>b!=null&&!b.IsErased&&((BlockTableRecord)tr.GetObject(b.BlockTableRecord,OpenMode.ForRead)).Name==RoomService.RoomBlockName).ToList();
    }
    // 2.0.2.4: room blocks with attributes, rounded frame, new layer, replace direct text, split rooms.
    static void RoomBlockCase(Database db,List<string> output)
    {
        const string source="ROOM_OLD_BLOCKS";const string layer="Mr.T Phòng mới thử";
        ObjectId direct;
        using(var tr=db.TransactionManager.StartTransaction())
        {
            var layers=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForWrite);
            var l=new LayerTableRecord{Name=source};layers.Add(l);tr.AddNewlyCreatedDBObject(l,true);
            var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
            var t=new DBText{TextString="601",Position=new Point3d(10000,100,0),Height=5,LayerId=l.ObjectId};space.AppendEntity(t);tr.AddNewlyCreatedDBObject(t,true);direct=t.ObjectId;
            var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
            var def=new BlockTableRecord{Name="BLK_SHARED_602"};table.Add(def);tr.AddNewlyCreatedDBObject(def,true);
            var s=new DBText{TextString="602",Position=Point3d.Origin,Height=5,LayerId=l.ObjectId};def.AppendEntity(s);tr.AddNewlyCreatedDBObject(s,true);
            var br=new BlockReference(new Point3d(12000,0,0),def.ObjectId){Rotation=Math.PI/2};space.AppendEntity(br);tr.AddNewlyCreatedDBObject(br,true);
            var def603=new BlockTableRecord{Name="BLK_SHARED_603"};table.Add(def603);tr.AddNewlyCreatedDBObject(def603,true);
            var t603=new DBText{TextString="603",Position=Point3d.Origin,Height=5,LayerId=l.ObjectId};def603.AppendEntity(t603);tr.AddNewlyCreatedDBObject(t603,true);
            var i603=new BlockReference(new Point3d(14000,0,0),def603.ObjectId);space.AppendEntity(i603);tr.AddNewlyCreatedDBObject(i603,true);
            foreach(var x in new[]{18000d,16000d}){var t604=new DBText{TextString="604",Position=new Point3d(x,0,0),Height=5,LayerId=l.ObjectId};space.AppendEntity(t604);tr.AddNewlyCreatedDBObject(t604,true);}
            tr.Commit();
        }
        var catalog=RoomCatalog.Build(new[]{new RoomEntry{Id="601",OldName="601",NewName="Phòng họp giao ban",ExcelRow=2},
            new RoomEntry{Id="602",OldName="602",NewName="Kho dịch truyền",ExcelRow=3},new RoomEntry{Id="602",OldName="602",NewName="Kho huyết thanh",ExcelRow=4},
            new RoomEntry{Id="603",OldName="603",NewName="Phòng trực",ExcelRow=5},
            new RoomEntry{Id="604",OldName="604",NewName="Phòng A",ExcelRow=6},new RoomEntry{Id="604",OldName="604",NewName="Phòng B",ExcelRow=7}});
        // A 2.0.2.3 MTEXT label already made for 603 must become a block, not block 603.
        var old603=RoomNameMatcher.Match(RoomService.ScanNames(db,db.CurrentSpaceId,source),catalog,true,new RoomMatchOptions{CreateLabels=true}).Single(h=>h.Text=="603"&&h.Ready);
        RoomService.ApplyMatches(db,db.CurrentSpaceId,new[]{old603},true,RoomCatalog.DefaultLayer,RoomCatalog.DefaultStyle,false,null);
        var legacyLabel=old603.Label;
        var options=new RoomMatchOptions{CreateLabels=true,Blocks=true,ReplaceOld=true};
        var style=new RoomLabelStyle{Layer=layer,Height=300,Width=2000,Upper=true,Frame=RoomLabelStyle.FrameRounded,Pad=.4,Radius=.6,ReplaceOld=true,LayoutDecided=true};
        Func<List<RoomHit>> match=()=>RoomNameMatcher.Match(RoomService.ScanNames(db,db.CurrentSpaceId,source),catalog,true,options);
        var ready=match().Where(h=>h.Ready).ToList();
        Check(ready.Count==5&&ready.Where(h=>h.Text=="604").All(h=>h.Splits.Count==1&&h.Review)&&ready.Single(h=>h.Text=="602").Splits.Count==2&&ready.Single(h=>h.Text=="601").Action==RoomNameMatcher.ActionReplace&&ready.Single(h=>h.Text=="603").Action==RoomNameMatcher.ActionUpgrade,"Direct 601 is replaced; shared 602 is a split; the old 603 MTEXT label is upgraded");
        var done=RoomService.ApplyBlocks(db,db.CurrentSpaceId,ready,true,style,null);
        Check(done.Labels==6&&done.Replaced==3&&done.Upgraded==1&&legacyLabel.IsErased,"Six room blocks created, three old texts replaced and one old MTEXT label upgraded");
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            Check(direct.IsErased,"The old direct text is merged into the block (erased)");
            var blocks=RoomBlocks(tr,db).Where(b=>b.Layer==layer).ToList();
            Check(blocks.Count==6,"Blocks sit on the new layer, created when missing");
            var b604=blocks.Where(b=>Attributes(tr,b)[RoomService.TagId].StartsWith("604-")).OrderBy(b=>b.Position.X).ToList();
            Check(b604.Count==2&&Attributes(tr,b604[0])[RoomService.TagName]=="PHÒNG A"&&Math.Abs(b604[0].Position.X-16000)<100&&Attributes(tr,b604[1])[RoomService.TagName]=="PHÒNG B"&&Math.Abs(b604[1].Position.X-18000)<100,"Split 604 at two places: left place gets Phòng A, right place gets Phòng B");
            Check(b604.All(b=>b.ColorIndex==1&&Attributes(tr,b)[RoomService.TagNote].Contains("cần kiểm tra"))&&blocks.Where(b=>Attributes(tr,b)[RoomService.TagId]=="601").All(b=>b.ColorIndex==158),"Rooms to check are red with a note; normal rooms use colour 158");
            var a601=blocks.Select(b=>Attributes(tr,b)).Single(a=>a[RoomService.TagId]=="601");
            Check(a601[RoomService.TagName]=="PHÒNG HỌP GIAO BAN"&&a601[RoomService.TagOld]=="601"&&a601[RoomService.TagNew]=="Phòng họp giao ban"&&a601[RoomService.TagStatus]==RoomCatalog.StatusRename,"601 block: upper-case name, old name, new name and status attributes");
            var split=blocks.Where(b=>Attributes(tr,b)[RoomService.TagId].StartsWith("602-")).ToList();
            Check(split.Count==2&&split.All(b=>Attributes(tr,b)[RoomService.TagStatus]==RoomCatalog.StatusSplit)&&split[0].Position.DistanceTo(split[1].Position)>300&&split.All(b=>Math.Abs(b.Rotation-Math.PI/2)<1e-9),"Split rooms 602-1/602-2 are stacked apart and follow the 90° block");
            var name=blocks.Select(b=>b.AttributeCollection.Cast<ObjectId>().Select(id=>(AttributeReference)tr.GetObject(id,OpenMode.ForRead)).Single(a=>a.Tag==RoomService.TagName)).ToList();
            Check(name.All(a=>a.IsMTextAttribute&&Math.Abs(a.MTextAttribute.TextHeight-300)<1e-9&&Math.Abs(a.MTextAttribute.Width-2000)<1e-9&&a.Layer==layer),"Name attribute uses the chosen height 300 and MTEXT width 2000: "+String.Join("; ",name.Select(a=>a.IsMTextAttribute+" h="+a.MTextAttribute.TextHeight+" w="+a.MTextAttribute.Width+" ah="+a.Height+" "+a.Layer)));
            var tag=RoomService.ReadTag(db,name[0].ObjectId);
            Check(tag!=null&&tag.Upper&&!String.IsNullOrEmpty(tag.Frame),"Name attribute carries MRT_ROOM_V1 with the frame handle");
            var frames=((BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForRead)).Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead) as Polyline).Where(p=>p!=null&&p.Layer==layer).ToList();
            Check(frames.Count==6&&frames.Count(p=>p.ColorIndex==1)==4&&frames.All(p=>p.Closed&&p.NumberOfVertices==8&&Enumerable.Range(0,8).Count(i=>p.GetBulgeAt(i)>0.4)==4),"Each room has a closed rounded frame on the same layer");
            var block601=blocks.Single(b=>Attributes(tr,b)[RoomService.TagId]=="601");
            var frame601=frames.OrderBy(p=>p.GeometricExtents.MinPoint.DistanceTo(block601.Position)).First();
            var ext=frame601.GeometricExtents;
            Check(ext.MinPoint.X<block601.Position.X&&ext.MaxPoint.X>block601.Position.X&&ext.MinPoint.Y<block601.Position.Y&&ext.MaxPoint.Y>block601.Position.Y&&ext.MaxPoint.Y-ext.MinPoint.Y>300,"The frame encloses the room name");
            var nameAttr=block601.AttributeCollection.Cast<ObjectId>().Select(id=>(AttributeReference)tr.GetObject(id,OpenMode.ForRead)).Single(x=>x.Tag==RoomService.TagName);var nameExt=new Extents3d();using(var nm=nameAttr.MTextAttribute)using(var corners=nm.GetBoundingPoints())foreach(Point3d c in corners)nameExt.AddPoint(c);
            Check(nameExt.MinPoint.X>=ext.MinPoint.X&&nameExt.MaxPoint.X<=ext.MaxPoint.X&&nameExt.MinPoint.Y>=ext.MinPoint.Y&&nameExt.MaxPoint.Y<=ext.MaxPoint.Y
                &&Math.Abs((nameExt.MinPoint.X+nameExt.MaxPoint.X)/2-block601.Position.X)<300*0.6,"Every letter of the name lies inside the frame and the name is centred: name "+nameExt.MinPoint+"-"+nameExt.MaxPoint+" frame "+ext.MinPoint+"-"+ext.MaxPoint);
            var groups=(DBDictionary)tr.GetObject(db.GroupDictionaryId,OpenMode.ForRead);
            bool grouped=false;foreach(DBDictionaryEntry e in groups){var g=tr.GetObject(e.Value,OpenMode.ForRead) as Group;if(g!=null&&g.Has(block601)&&g.Has(frame601))grouped=true;}Check(grouped,"Block and frame are grouped");
        }
        Check(!match().Any(h=>h.Ready),"Running again creates no duplicate blocks");
        var widthBefore=0d;
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var f=((BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForRead)).Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead) as Polyline).Where(p=>p!=null&&p.Layer==layer).ToList();
            widthBefore=f.Max(p=>p.GeometricExtents.MaxPoint.X-p.GeometricExtents.MinPoint.X);
        }
        var plan=RoomService.Inspect(db,catalog,false);
        var mine=plan.Rows.Where(r=>r.RoomId=="601"||(r.RoomId??"").StartsWith("602-")).ToList();
        Check(mine.Count==3&&mine.All(r=>r.Ready)&&mine.Single(r=>r.RoomId=="601").After=="601","Update finds the block names by ID and keeps upper case");
        RoomService.Apply(db,plan);
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var blocks=RoomBlocks(tr,db).Where(b=>b.Layer==layer).ToList();
            Check(blocks.Select(b=>Attributes(tr,b)).Single(a=>a[RoomService.TagId]=="601")[RoomService.TagName]=="601","Switching back shows the old name in the block");
            var f=((BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForRead)).Cast<ObjectId>().Select(id=>tr.GetObject(id,OpenMode.ForRead) as Polyline).Where(p=>p!=null&&p.Layer==layer).ToList();
            Check(f.Max(p=>p.GeometricExtents.MaxPoint.X-p.GeometricExtents.MinPoint.X)<widthBefore,"Frames are redrawn to fit the shorter name");
        }
        // 2.0.2.5: wipeout follows the frame; the manager edits blocks in place.
        var masked=new RoomLabelStyle{Layer=layer,Height=300,Width=2400,Mask=true,Frame=RoomLabelStyle.FrameRounded,Pad=.4,Radius=.6,LayoutDecided=true};
        var catalog2=RoomCatalog.Build(new[]{new RoomEntry{Id="605",OldName="605",NewName="WC"}});
        using(var tr=db.TransactionManager.StartTransaction())
        {
            var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);var lt=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
            var t=new DBText{TextString="605",Position=new Point3d(20000,0,0),Height=5,LayerId=lt[source]};space.AppendEntity(t);tr.AddNewlyCreatedDBObject(t,true);tr.Commit();
        }
        var r605=RoomNameMatcher.Match(RoomService.ScanNames(db,db.CurrentSpaceId,source),catalog2,true,options).Where(h=>h.Ready&&h.Text=="605").ToList();
        RoomService.ApplyBlocks(db,db.CurrentSpaceId,r605,true,masked,null);
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var b=RoomBlocks(tr,db).Single(x=>Attributes(tr,x)[RoomService.TagId]=="605");
            var tag=RoomService.ReadTag(db,b.AttributeCollection.Cast<ObjectId>().Single(id=>((AttributeReference)tr.GetObject(id,OpenMode.ForRead)).Tag==RoomService.TagName));
            var frame=(Polyline)tr.GetObject(db.GetObjectId(false,new Handle(Convert.ToInt64(tag.Frame,16)),0),OpenMode.ForRead);
            var wipe=(Wipeout)tr.GetObject(db.GetObjectId(false,new Handle(Convert.ToInt64(tag.Wipeout,16)),0),OpenMode.ForRead);
            var fe=frame.GeometricExtents;var we=wipe.GeometricExtents;
            Check(we.MinPoint.X>=fe.MinPoint.X-1e-6&&we.MaxPoint.X<=fe.MaxPoint.X+1e-6&&we.MinPoint.Y>=fe.MinPoint.Y-1e-6&&we.MaxPoint.Y<=fe.MaxPoint.Y+1e-6&&(we.MaxPoint.X-we.MinPoint.X)>(fe.MaxPoint.X-fe.MinPoint.X)*0.95,
                "Wipeout matches the frame of a short name (not the MTEXT column width): wipe "+we.MinPoint+"-"+we.MaxPoint+" frame "+fe.MinPoint+"-"+fe.MaxPoint);
            Check(fe.MaxPoint.X-fe.MinPoint.X<2400,"A short name keeps a short frame even with MTEXT width 2400");
        }
        var listed=RoomService.ListRoomBlocks(db);
        var row=listed.Single(x=>x.Id=="605");
        Check(row.Name=="WC"&&row.Height==300&&row.Width==2400&&row.Mask&&row.Frame==RoomLabelStyle.FrameRounded&&listed.Count(x=>x.Id.StartsWith("60"))>=6,"Manager lists room blocks with name, size, frame and wipeout");
        var edit=row.Copy();edit.Name="NHÀ VỆ SINH NỮ";edit.Height=200;edit.Checked=true;edit.Frame=RoomLabelStyle.FrameSlot;edit.Mask=false;edit.Note="Sửa tay";edit.Layer="Mr.T Phòng sửa";
        Check(RoomService.SaveRoomBlocks(db,new[]{edit})==1,"Manager saves one edited room");
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var b=RoomBlocks(tr,db).Single(x=>Attributes(tr,x)[RoomService.TagId]=="605");var a=Attributes(tr,b);
            var name=b.AttributeCollection.Cast<ObjectId>().Select(id=>(AttributeReference)tr.GetObject(id,OpenMode.ForRead)).Single(x=>x.Tag==RoomService.TagName);
            var tag=RoomService.ReadTag(db,name.ObjectId);
            Check(a[RoomService.TagName]=="NHÀ VỆ SINH NỮ"&&a[RoomService.TagNote]=="Sửa tay"&&Math.Abs(name.MTextAttribute.TextHeight-200)<1e-9&&b.ColorIndex==158&&b.Layer=="Mr.T Phòng sửa","Name, note, height, colour and a new layer are written in place");
            Check(String.IsNullOrEmpty(tag.Wipeout)&&tag.FrameShape==RoomLabelStyle.FrameSlot&&tag.LastText=="NHÀ VỆ SINH NỮ","Wipeout removed, frame switched to slot, tag follows the edit");
            var frame=(Polyline)tr.GetObject(db.GetObjectId(false,new Handle(Convert.ToInt64(tag.Frame,16)),0),OpenMode.ForRead);
            Check(frame.NumberOfVertices==4&&frame.Layer=="Mr.T Phòng sửa"&&frame.ColorIndex==158,"Frame redrawn as a slot on the new layer and colour");
        }
        var plan2=RoomService.Inspect(db,null,false);
        Check(plan2.Rows.Single(x=>x.RoomId=="605").Ready,"An edited room still switches old/new without being flagged as manual");
        // 2.0.2.7: Max lines, Width factor, Checked colour and stale frame handles.
        var longName=listed.Single(x=>x.Id=="605").Copy();longName.Name="PHÒNG QUẢN LÝ THUỐC THỬ NGHIỆM LÂM SÀNG";longName.Height=200;longName.Width=0;longName.MaxLines=3;longName.WidthFactor=1;
        longName.Layer="Mr.T Phòng sửa";longName.Frame=RoomLabelStyle.FrameRounded;longName.Mask=true;longName.Checked=true;longName.Note="Sửa tay";
        RoomService.SaveRoomBlocks(db,new[]{longName},158,1);
        double wide,tall;
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var b=RoomBlocks(tr,db).Single(x=>Attributes(tr,x)[RoomService.TagId]=="605");
            var n=b.AttributeCollection.Cast<ObjectId>().Select(id=>(AttributeReference)tr.GetObject(id,OpenMode.ForRead)).Single(x=>x.Tag==RoomService.TagName);
            using(var m=n.MTextAttribute){wide=m.ActualWidth;tall=m.ActualHeight;
                Check(m.Width==0&&m.Contents.Split(new[]{"\\P"},StringSplitOptions.None).Length==3&&tall>200*2.5&&tall<200*6&&RoomLayout.Plain(m.Text)=="PHÒNG QUẢN LÝ THUỐC THỬ NGHIỆM LÂM SÀNG","Max lines 3 splits the long name into exactly 3 lines: width "+m.Width+" height "+tall+" actualW "+m.ActualWidth+" spacing "+m.LineSpacingFactor+"/"+m.LineSpaceDistance+" contents "+m.Contents+" style "+m.TextStyleName);}
            Check(b.ColorIndex==158,"Checked room takes the normal colour");
        }
        var narrow=longName.Copy();narrow.WidthFactor=.8;narrow.MaxLines=0;narrow.Checked=false;RoomService.SaveRoomBlocks(db,new[]{narrow},158,1);
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var b=RoomBlocks(tr,db).Single(x=>Attributes(tr,x)[RoomService.TagId]=="605");
            var n=b.AttributeCollection.Cast<ObjectId>().Select(id=>(AttributeReference)tr.GetObject(id,OpenMode.ForRead)).Single(x=>x.Tag==RoomService.TagName);
            using(var m=n.MTextAttribute)Check(m.Width==0&&m.ActualHeight<200*1.5&&m.Text=="PHÒNG QUẢN LÝ THUỐC THỬ NGHIỆM LÂM SÀNG"&&m.Contents.Contains("\\W0.8;"),"Max lines 0 keeps one line; Width factor 0.8 is written to the name");
            Check(b.ColorIndex==1,"Unchecked room takes the review colour");
        }
        // Simulate a copy into another drawing: the group is gone and the stored frame handle names an unrelated polyline.
        ObjectId decoy;Point3d decoyStart;
        using(var tr=db.TransactionManager.StartTransaction())
        {
            var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
            var pl=new Polyline();pl.AddVertexAt(0,new Point2d(-5000,-5000),0,0,0);pl.AddVertexAt(1,new Point2d(-4000,-5000),0,0,0);space.AppendEntity(pl);tr.AddNewlyCreatedDBObject(pl,true);decoy=pl.ObjectId;decoyStart=pl.StartPoint;
            var b=RoomBlocks(tr,db).Single(x=>Attributes(tr,x)[RoomService.TagId]=="605");
            using(var reactors=b.GetPersistentReactorIds())foreach(ObjectId r in reactors){var g=tr.GetObject(r,OpenMode.ForWrite) as Group;if(g!=null)g.Erase();}
            tr.Commit();
        }
        using(var tr=db.TransactionManager.StartTransaction())
        {
            var b=RoomBlocks(tr,db).Single(x=>Attributes(tr,x)[RoomService.TagId]=="605");
            var n=b.AttributeCollection.Cast<ObjectId>().Select(id=>(AttributeReference)tr.GetObject(id,OpenMode.ForRead)).Single(x=>x.Tag==RoomService.TagName);
            var tag=RoomService.ReadTag(db,n.ObjectId);tag.Frame=decoy.Handle.ToString();tag.Wipeout=decoy.Handle.ToString();
            n.UpgradeOpen();if(n.ExtensionDictionary.IsNull)n.CreateExtensionDictionary();
            var d=(DBDictionary)tr.GetObject(n.ExtensionDictionary,OpenMode.ForWrite);var xr=(Xrecord)tr.GetObject(d.GetAt("MRT_ROOM_V1"),OpenMode.ForWrite);
            var json=tag.Serialize();var values=new List<TypedValue>();for(int i=0;i<json.Length;i+=200)values.Add(new TypedValue((int)DxfCode.Text,json.Substring(i,Math.Min(200,json.Length-i))));
            using(var rb=new ResultBuffer(values.ToArray()))xr.Data=rb;tr.Commit();
        }
        var copied=RoomService.ListRoomBlocks(db).Single(x=>x.Id=="605");
        Check(copied.Frame==RoomLabelStyle.FrameNone&&!copied.Mask,"A block whose stored frame handle points elsewhere shows no frame instead of a foreign object");
        copied.Frame=RoomLabelStyle.FrameRounded;copied.Mask=true;RoomService.SaveRoomBlocks(db,new[]{copied},158,1);
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var pl=(Polyline)tr.GetObject(decoy,OpenMode.ForRead);
            Check(!decoy.IsErased&&pl.NumberOfVertices==2&&pl.StartPoint==decoyStart,"The unrelated polyline named by the stale handle is left untouched");
            var b=RoomBlocks(tr,db).Single(x=>Attributes(tr,x)[RoomService.TagId]=="605");
            var tag=RoomService.ReadTag(db,b.AttributeCollection.Cast<ObjectId>().Single(id=>((AttributeReference)tr.GetObject(id,OpenMode.ForRead)).Tag==RoomService.TagName));
            Check(tag.Frame!=decoy.Handle.ToString()&&tag.Wipeout!=decoy.Handle.ToString()&&RoomService.ListRoomBlocks(db).Single(x=>x.Id=="605").Mask,"A new frame and wipeout are created and grouped with the block");
        }
        // 2.0.2.8: MA_GOC, plate line, stable split parts.
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var parts=RoomBlocks(tr,db).Where(x=>Attributes(tr,x)[RoomService.TagId].StartsWith("602-")).ToList();
            Check(parts.Count==2&&parts.All(x=>Attributes(tr,x)[RoomService.TagParent]=="602"&&Attributes(tr,x)[RoomService.TagOld]=="602"),"Split parts carry MA_GOC 602 and keep the plate name 602 in TEN_CU");
        }
        var swapped=RoomCatalog.Build(new[]{new RoomEntry{Id="602",OldName="602",NewName="Kho huyết thanh",ExcelRow=3},new RoomEntry{Id="602",OldName="602",NewName="Kho dịch truyền",ExcelRow=4}});
        var keep=RoomService.Inspect(db,swapped,true).Rows.Where(x=>(x.RoomId??"").StartsWith("602-")).ToList();
        Check(keep.Count==2&&keep.All(x=>x.Ready&&x.Source.NewName==RoomService.ReadTag(db,x.Id).NewName)&&keep.Select(x=>x.Source.NewName).Distinct().Count()==2,"Swapping the Excel rows of a split room changes no name: parts are matched by their new name");
        var p601=RoomService.ListRoomBlocks(db).Single(x=>x.Id=="601").Copy();p601.ShowPlate=true;p601.Name="PHÒNG HỌP GIAO BAN";
        // Remove MA_GOC from this insert to stand for a block made before 2.0.2.8.
        using(var tr=db.TransactionManager.StartTransaction())
        {
            var b=RoomBlocks(tr,db).Single(x=>Attributes(tr,x)[RoomService.TagId]=="601");
            foreach(ObjectId aid in b.AttributeCollection){var ar=(AttributeReference)tr.GetObject(aid,OpenMode.ForWrite);if(ar.Tag==RoomService.TagParent)ar.Erase();}
            tr.Commit();
        }
        Check(!RoomService.ListRoomBlocks(db).Single(x=>x.Id=="601").ShowPlate,"Plate line is off by default");
        RoomService.SaveRoomBlocks(db,new[]{p601},158,1);
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var b=RoomBlocks(tr,db).Single(x=>Attributes(tr,x)[RoomService.TagId]=="601");
            var plate=b.AttributeCollection.Cast<ObjectId>().Select(id=>(AttributeReference)tr.GetObject(id,OpenMode.ForRead)).Single(x=>x.Tag==RoomService.TagOld);
            var name=b.AttributeCollection.Cast<ObjectId>().Select(id=>(AttributeReference)tr.GetObject(id,OpenMode.ForRead)).Single(x=>x.Tag==RoomService.TagName);
            Check(Attributes(tr,b).ContainsKey(RoomService.TagParent)&&Attributes(tr,b)[RoomService.TagParent]=="601","A block missing MA_GOC gets it back when saved");
            Check(!plate.Invisible&&plate.TextString=="601"&&Math.Abs(plate.Height-name.MTextAttribute.TextHeight*0.7)<1e-6&&plate.AlignmentPoint.Y<name.MTextAttribute.Location.Y,"Show plate puts the old name 601 small under the new name");
            var tag=RoomService.ReadTag(db,name.ObjectId);
            var frame=(Polyline)tr.GetObject(db.GetObjectId(false,new Handle(Convert.ToInt64(tag.Frame,16)),0),OpenMode.ForRead);
            Check(frame.GeometricExtents.MinPoint.Y<plate.AlignmentPoint.Y-plate.Height*0.9,"The frame grows to include the plate line with room below it");
            try{var pe=plate.GeometricExtents;Check(pe.MinPoint.Y>frame.GeometricExtents.MinPoint.Y&&pe.MinPoint.X>frame.GeometricExtents.MinPoint.X&&pe.MaxPoint.X<frame.GeometricExtents.MaxPoint.X,"The plate text lies fully inside the frame");}
            catch(Autodesk.AutoCAD.Runtime.Exception){}
        }
        // Excel now writes (Chưa rõ) for 601: the block shows (CHƯA RÕ), turns red, shows the plate name and gets the advice as note.
        var unknownExcel=RoomCatalog.Build(new[]{new RoomEntry{Id="601",OldName="601",NewName="(Chưa rõ)"}});
        var toUnknown=RoomService.Inspect(db,unknownExcel,true);var u601=toUnknown.Rows.Single(x=>x.RoomId=="601");
        Check(u601.Ready&&String.Equals(RoomLayout.Plain(u601.After),"(CHƯA RÕ)",StringComparison.CurrentCultureIgnoreCase),"Update offers (CHƯA RÕ) for a room Excel marks unknown");
        RoomService.Apply(db,toUnknown,1);
        var i601=RoomService.ListRoomBlocks(db).Single(x=>x.Id=="601");
        Check(String.Equals(RoomLayout.Plain(i601.Name),"(CHƯA RÕ)",StringComparison.CurrentCultureIgnoreCase)&&i601.Status==RoomCatalog.StatusPending&&!i601.Checked&&i601.Color==1&&i601.ShowPlate&&i601.Attention==RoomAttention.KindUnknown&&(i601.Note??"").StartsWith("Excel ghi"),"After the update 601 shows (CHƯA RÕ) in red with the plate line and a note");
        var named=RoomCatalog.Build(new[]{new RoomEntry{Id="601",OldName="601",NewName="Kho dịch truyền"}});
        RoomService.Apply(db,RoomService.Inspect(db,named,true),1);
        i601=RoomService.ListRoomBlocks(db).Single(x=>x.Id=="601");
        Check(String.Equals(RoomLayout.Plain(i601.Name),"Kho dịch truyền",StringComparison.CurrentCultureIgnoreCase)&&!i601.Checked&&(i601.Note??"").StartsWith("Đã có tên mới"),"When Excel later gives the name, the block takes it and stays red until Checked");
        output.Add("PASS: room blocks — new layer, height/width, upper case, frame+group, replace old text, split, rerun, switch, wipeout, manager edits, MA_GOC, plate line, stable split parts, (Chưa rõ) update.");
    }
    // UNDO check on the active drawing: FIX builds a block with 515, APPLY labels it in its
    // own command, the script runs UNDO 1, CHECK expects the block kept and the label gone.
    static void Say(string text)
    {
        File.AppendAllLines(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),"RoomNativeUndo.txt"),new[]{text});
        var doc=Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument;if(doc!=null)doc.Editor.WriteMessage("\n"+text+"\n");
    }
    static int Labels(Database db)
    {
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForRead);
            return space.Cast<ObjectId>().SelectMany(id=>{var br=tr.GetObject(id,OpenMode.ForRead) as BlockReference;return br==null?new[]{id}:br.AttributeCollection.Cast<ObjectId>().ToArray();}).Count(id=>{var tag=RoomService.ReadTag(db,id);return tag!=null&&tag.Id=="515";});
        }
    }
    [CommandMethod("MRTROOMSUNDOFIX",CommandFlags.Modal)]public static void UndoFixture()
    {
        var db=HostApplicationServices.WorkingDatabase;
        using(var tr=db.TransactionManager.StartTransaction())
        {
            var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
            var def=new BlockTableRecord{Name="UNDO_ROOM"};table.Add(def);tr.AddNewlyCreatedDBObject(def,true);
            var t=new DBText{TextString="515",Position=Point3d.Origin,Height=2};def.AppendEntity(t);tr.AddNewlyCreatedDBObject(t,true);
            var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
            var br=new BlockReference(new Point3d(50,50,0),def.ObjectId);space.AppendEntity(br);tr.AddNewlyCreatedDBObject(br,true);tr.Commit();
        }
        Say("UNDO fixture ready");
    }
    [CommandMethod("MRTROOMSUNDOAPPLY",CommandFlags.Modal)]public static void UndoApply()
    {
        var db=HostApplicationServices.WorkingDatabase;
        var catalog=RoomCatalog.Build(new[]{new RoomEntry{Id="515",OldName="515",NewName="615"}});
        var ready=RoomNameMatcher.Match(RoomService.ScanNames(db,db.CurrentSpaceId,null),catalog,true,new RoomMatchOptions{CreateLabels=true,Blocks=true}).Where(h=>h.Ready).ToList();
        var done=RoomService.ApplyBlocks(db,db.CurrentSpaceId,ready,true,new RoomLabelStyle{Layer="Mr.T UNDO thử"},null);
        Say("UNDO apply labels="+done.Labels+" count="+Labels(db));
    }
    [CommandMethod("MRTROOMSUNDOCHECK",CommandFlags.Modal)]public static void UndoCheck()
    {
        var db=HostApplicationServices.WorkingDatabase;bool block;
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())block=((BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead)).Has("UNDO_ROOM");
        int n=Labels(db);
        Say((block&&n==0?"RESULT: PASS":"RESULT: FAIL")+" UNDO removes the label (labels="+n+", block kept="+block+")");
    }
    [CommandMethod("MRTROOMS2016TEST",CommandFlags.Modal)]public static void Run()
    {
        var old=HostApplicationServices.WorkingDatabase;var output=new List<string>();try{using(var db=new Database(true,true)){
            HostApplicationServices.WorkingDatabase=db;var entry=new RoomEntry{Id="PHÒNG KHÁM",OldName="PHÒNG KHÁM",NewName="PHÒNG ĐIỀU TRỊ"};var id=RoomService.Place(db,entry,new Point3d(50,100,0),Vector3d.ZAxis,Vector3d.XAxis,25,false);
            var plan=RoomService.Inspect(db,null,true);Check(plan.Rows.Count==1&&plan.Rows[0].Ready,"Inserted managed room must be found.");Check(RoomService.Apply(db,plan)==1,"Switch to new name");
            using(var tr=db.TransactionManager.StartOpenCloseTransaction()){var m=(MText)tr.GetObject(id,OpenMode.ForRead);Check(m.Text==entry.NewName&&m.Location==new Point3d(50,100,0)&&m.TextHeight==25,"Text changes but location/height stay unchanged");}
            var catalog=RoomCatalog.Build(new[]{new RoomEntry{Id="PHÒNG KHÁM",OldName="PHÒNG CŨ ĐỔI",NewName="PHÒNG MỚI ĐỔI"}});plan=RoomService.Inspect(db,catalog,true);Check(plan.Rows[0].RoomId==entry.Id&&plan.Rows[0].After=="PHÒNG MỚI ĐỔI","Excel refresh uses immutable original ID");RoomService.Apply(db,plan);
            plan=RoomService.Inspect(db,null,false);Check(plan.Rows[0].After=="PHÒNG CŨ ĐỔI","Stored updated old name can be restored without Excel");RoomService.Apply(db,plan);
            using(var tr=db.TransactionManager.StartTransaction()){var m=(MText)tr.GetObject(id,OpenMode.ForWrite);m.Contents="SỬA THỦ CÔNG";tr.Commit();}plan=RoomService.Inspect(db,catalog,true);Check(plan.Rows.Count==1&&!plan.Rows[0].Ready&&plan.Rows[0].Reason.Contains("thủ công"),"Manual edit must be skipped");
            ObjectId legacy;
            using(var tr=db.TransactionManager.StartTransaction())
            {
                var owner=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
                var txt=new DBText{TextString="Trực",Position=new Point3d(10,25,0),Rotation=.3,Height=12};
                legacy=owner.AppendEntity(txt);tr.AddNewlyCreatedDBObject(txt,true);tr.Commit();
            }
            var list=RoomCatalog.Build(new[]{new RoomEntry{Id="T2",OldName="TRỰC",NewName="Trực ngày"}});
            var hits=RoomNameMatcher.Match(RoomService.ScanNames(db,db.CurrentSpaceId,"0"),list,true);
            var one=hits.Single(h=>h.Ready);
            Check(one.Id==legacy,"Find unique legacy TEXT on specified layer");
            RoomService.Adopt(db,db.CurrentSpaceId,new[]{one},true,RoomCatalog.DefaultLayer,RoomCatalog.DefaultStyle);
            using(var tr=db.TransactionManager.StartOpenCloseTransaction())
            {
                var t=(DBText)tr.GetObject(legacy,OpenMode.ForRead);
                Check(t.TextString=="Trực ngày"&&t.Layer==RoomCatalog.DefaultLayer&&t.Position==new Point3d(10,25,0)
                    &&Math.Abs(t.Rotation-.3)<1e-8&&t.Height==12,"Adoption preserves TEXT handle and geometry");
            }
            Check(!RoomNameMatcher.Match(RoomService.ScanNames(db,db.CurrentSpaceId,"0"),list,true).Any(h=>h.Ready),"Second scan is idempotent");
            RoomService.Apply(db,RoomService.Inspect(db,list,false));
            using(var tr=db.TransactionManager.StartOpenCloseTransaction())
                Check(((DBText)tr.GetObject(legacy,OpenMode.ForRead)).TextString=="TRỰC","Adopted TEXT participates in old/new switching");
            BlockRoundTrip(db,id);
            BlockLabels(db,output);
            RoomBlockCase(db,output);
            output.Add("RESULT: PASS — create, ID, Excel refresh, switch, geometry, manual edit skip.");
        }}catch(System.Exception ex){output.Add("RESULT: FAIL "+ex);}finally{HostApplicationServices.WorkingDatabase=old;File.WriteAllLines(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),"RoomNativeRuntime.txt"),output);var doc=Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument;if(doc!=null)doc.Editor.WriteMessage("\n"+String.Join("\n",output)+"\n");}
    }
}
