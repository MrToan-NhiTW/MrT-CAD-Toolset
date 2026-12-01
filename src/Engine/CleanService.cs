using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using MedGas2024.Core;
using CoreApp=Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace MedGas2024.Engine
{
    // What PURGE would remove on its first pass (more may follow once these are gone).
    public sealed class PurgePreview
    {
        public readonly SortedDictionary<string,int> Kinds=new SortedDictionary<string,int>(StringComparer.Ordinal);
        public int ZeroLength,EmptyText,KeptMrT;
        public int Total{get{return Kinds.Values.Sum()+ZeroLength+EmptyText;}}
        public string Summary()
        {
            var parts=Kinds.Select(k=>k.Value+" "+k.Key).ToList();
            if(ZeroLength>0)parts.Add(ZeroLength+" đối tượng dài 0");
            if(EmptyText>0)parts.Add(EmptyText+" chữ rỗng");
            return (parts.Count==0?"không có gì để xóa ở lượt đầu":String.Join(", ",parts))+(KeptMrT>0?"; giữ "+KeptMrT+" mục chuẩn Mr.T chưa dùng":"");
        }
    }
    public sealed class PurgeResult
    {
        public int Removed,ZeroLength,EmptyText,Passes;
        public readonly SortedDictionary<string,int> Kinds=new SortedDictionary<string,int>(StringComparer.Ordinal);
        public string Summary()
        {
            var parts=Kinds.Select(k=>k.Value+" "+k.Key).ToList();
            if(ZeroLength>0)parts.Add(ZeroLength+" đối tượng dài 0");
            if(EmptyText>0)parts.Add(EmptyText+" chữ rỗng");
            return parts.Count==0?"không còn gì để xóa":String.Join(", ",parts);
        }
    }

    // Drawing Cleanup steps (MRTCLEAN): object Lineweight → ByLayer or 0.00 mm, polyline width → 0, OVERKILL, PURGE.
    public static class CleanService
    {
        const string KindBlock="block",KindLayer="layer",KindLinetype="linetype",KindTextStyle="kiểu chữ",KindDimStyle="kiểu kích thước",
            KindRegApp="Regapp",KindGroup="group rỗng",KindMline="kiểu Mline",KindTable="kiểu bảng",KindLeader="kiểu Multileader",KindMaterial="vật liệu";
        // editing: the block definition open in the Block Editor, whose objects may be changed too.
        static bool Usable(Transaction tr,Entity e,ObjectId editing)
        {
            var owner=tr.GetObject(e.OwnerId,OpenMode.ForRead) as BlockTableRecord;
            if(owner==null||(!owner.IsLayout&&(editing.IsNull||owner.ObjectId!=editing)))return false;
            var layer=(LayerTableRecord)tr.GetObject(e.LayerId,OpenMode.ForRead);
            return !layer.IsLocked&&!layer.IsDependent;
        }

        // ---------- Lineweight → ByLayer ----------
        public static List<ObjectId> LineweightTargets(Database db,IEnumerable<ObjectId> ids){return LineweightTargets(db,ids,ObjectId.Null);}
        public static List<ObjectId> LineweightTargets(Database db,IEnumerable<ObjectId> ids,ObjectId editing){return LineweightTargets(db,ids,editing,LineWeight.ByLayer);}
        public static List<ObjectId> LineweightTargets(Database db,IEnumerable<ObjectId> ids,ObjectId editing,LineWeight target)
        {
            var list=new List<ObjectId>();
            using(var tr=db.TransactionManager.StartOpenCloseTransaction())
                foreach(var id in ids.Where(x=>!x.IsNull&&x.IsValid&&!x.IsErased).Distinct())
                {
                    var e=tr.GetObject(id,OpenMode.ForRead) as Entity;
                    if(e!=null&&e.LineWeight!=target&&Usable(tr,e,editing))list.Add(id);
                }
            return list;
        }
        public static int SetLineweightByLayer(Database db,IEnumerable<ObjectId> ids){return SetLineweightByLayer(db,ids,ObjectId.Null);}
        public static int SetLineweightByLayer(Database db,IEnumerable<ObjectId> ids,ObjectId editing){return SetLineweight(db,ids,editing,LineWeight.ByLayer);}
        public static int SetLineweight(Database db,IEnumerable<ObjectId> ids,ObjectId editing,LineWeight target)
        {
            int n=0;
            using(var tr=db.TransactionManager.StartTransaction())
            {
                foreach(var id in ids.Where(x=>!x.IsNull&&x.IsValid&&!x.IsErased).Distinct())
                {
                    var e=tr.GetObject(id,OpenMode.ForRead) as Entity;
                    if(e==null||e.LineWeight==target||!Usable(tr,e,editing))continue;
                    e.UpgradeOpen();e.LineWeight=target;n++;
                }
                tr.Commit();
            }
            return n;
        }

        // ---------- Polyline width → 0 ----------
        static bool Wide(Transaction tr,Entity e)
        {
            var pl=e as Polyline;
            if(pl!=null)return Enumerable.Range(0,pl.NumberOfVertices).Any(i=>pl.GetStartWidthAt(i)!=0||pl.GetEndWidthAt(i)!=0);
            var p2=e as Polyline2d;
            if(p2!=null)return p2.DefaultStartWidth!=0||p2.DefaultEndWidth!=0||p2.Cast<ObjectId>().Any(v=>{var x=(Vertex2d)tr.GetObject(v,OpenMode.ForRead);return x.StartWidth!=0||x.EndWidth!=0;});
            return false;
        }
        // Polylines with any width, except dots (zero length with width, which would vanish).
        public static List<ObjectId> WidthTargets(Database db,IEnumerable<ObjectId> ids,ObjectId editing,out int dots)
        {
            var list=new List<ObjectId>();dots=0;
            using(var tr=db.TransactionManager.StartOpenCloseTransaction())
                foreach(var id in ids.Where(x=>!x.IsNull&&x.IsValid&&!x.IsErased).Distinct())
                {
                    var e=tr.GetObject(id,OpenMode.ForRead) as Entity;
                    if(e==null||!(e is Polyline||e is Polyline2d)||!Usable(tr,e,editing))continue;
                    bool wide;try{wide=Wide(tr,e);}catch(Autodesk.AutoCAD.Runtime.Exception){continue;}
                    if(!wide)continue;
                    if(Dot(e)){dots++;continue;}
                    list.Add(id);
                }
            return list;
        }
        public static int SetWidthZero(Database db,IEnumerable<ObjectId> ids,ObjectId editing)
        {
            int dots;var targets=WidthTargets(db,ids,editing,out dots);int n=0;
            using(var tr=db.TransactionManager.StartTransaction())
            {
                foreach(var id in targets)
                {
                    var e=(Entity)tr.GetObject(id,OpenMode.ForWrite);
                    var pl=e as Polyline;
                    if(pl!=null){for(int i=0;i<pl.NumberOfVertices;i++){pl.SetStartWidthAt(i,0);pl.SetEndWidthAt(i,0);}n++;continue;}
                    var p2=(Polyline2d)e;p2.DefaultStartWidth=0;p2.DefaultEndWidth=0;
                    foreach(ObjectId v in p2){var x=(Vertex2d)tr.GetObject(v,OpenMode.ForWrite);x.StartWidth=0;x.EndWidth=0;}
                    n++;
                }
                tr.Commit();
            }
            return n;
        }

        // ---------- OVERKILL ----------
        // Runs AutoCAD's own -OVERKILL on the objects (its current options: tolerance, ignored
        // properties...). Returns how many of them it erased (duplicates and merged overlaps).
        // Must be called from a document command, outside any open transaction.
        public static int Overkill(Document doc,IEnumerable<ObjectId> ids){return Overkill(doc,ids,ObjectId.Null);}
        public static int Overkill(Document doc,IEnumerable<ObjectId> ids,ObjectId editing)
        {
            var db=doc.Database;var live=new List<ObjectId>();
            using(var tr=db.TransactionManager.StartOpenCloseTransaction())
                foreach(var id in ids.Where(x=>!x.IsNull&&x.IsValid&&!x.IsErased).Distinct())
                {
                    var e=tr.GetObject(id,OpenMode.ForRead) as Entity;
                    if(e!=null&&Usable(tr,e,editing)&&!Dot(e))live.Add(id);
                }
            if(live.Count<2)return 0;
            var echo=CoreApp.GetSystemVariable("CMDECHO");
            try
            {
                CoreApp.SetSystemVariable("CMDECHO",0);
                doc.Editor.Command("_.-OVERKILL",SelectionSet.FromObjectIds(live.ToArray()),"","");
            }
            finally{try{CoreApp.SetSystemVariable("CMDECHO",echo);}catch(Exception){}}
            return live.Count(id=>id.IsErased);
        }

        // ---------- PURGE ----------
        static IEnumerable<Tuple<string,ObjectId,string>> Candidates(Transaction tr,Database db)
        {
            var bt=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
            foreach(ObjectId id in bt)
            {
                var b=(BlockTableRecord)tr.GetObject(id,OpenMode.ForRead);
                if(b.IsLayout||b.IsFromExternalReference||b.IsFromOverlayReference||b.IsDependent)continue;
                yield return Tuple.Create(KindBlock,id,b.Name);
            }
            var lt=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
            foreach(ObjectId id in lt)
            {
                var r=(LayerTableRecord)tr.GetObject(id,OpenMode.ForRead);
                if(r.IsDependent||id==db.Clayer||id==db.LayerZero||String.Equals(r.Name,"Defpoints",StringComparison.OrdinalIgnoreCase))continue;
                yield return Tuple.Create(KindLayer,id,r.Name);
            }
            var lts=(LinetypeTable)tr.GetObject(db.LinetypeTableId,OpenMode.ForRead);
            foreach(ObjectId id in lts)
            {
                var r=(LinetypeTableRecord)tr.GetObject(id,OpenMode.ForRead);
                if(r.IsDependent||id==db.Celtype||id==db.ContinuousLinetype||id==db.ByLayerLinetype||id==db.ByBlockLinetype)continue;
                yield return Tuple.Create(KindLinetype,id,r.Name);
            }
            var ts=(TextStyleTable)tr.GetObject(db.TextStyleTableId,OpenMode.ForRead);
            foreach(ObjectId id in ts)
            {
                var r=(TextStyleTableRecord)tr.GetObject(id,OpenMode.ForRead);
                if(r.IsDependent||id==db.Textstyle||r.IsShapeFile||String.Equals(r.Name,"Standard",StringComparison.OrdinalIgnoreCase)||r.Name.Length==0)continue;
                yield return Tuple.Create(KindTextStyle,id,r.Name);
            }
            var ds=(DimStyleTable)tr.GetObject(db.DimStyleTableId,OpenMode.ForRead);
            foreach(ObjectId id in ds)
            {
                var r=(DimStyleTableRecord)tr.GetObject(id,OpenMode.ForRead);
                if(r.IsDependent||id==db.Dimstyle||String.Equals(r.Name,"Standard",StringComparison.OrdinalIgnoreCase))continue;
                yield return Tuple.Create(KindDimStyle,id,r.Name);
            }
            var ra=(RegAppTable)tr.GetObject(db.RegAppTableId,OpenMode.ForRead);
            foreach(ObjectId id in ra)
            {
                var r=(RegAppTableRecord)tr.GetObject(id,OpenMode.ForRead);
                if(r.IsDependent||String.Equals(r.Name,"ACAD",StringComparison.OrdinalIgnoreCase))continue;
                yield return Tuple.Create(KindRegApp,id,r.Name);
            }
            foreach(var d in new[]{Tuple.Create(KindMline,db.MLStyleDictionaryId,db.CmlstyleID),Tuple.Create(KindTable,db.TableStyleDictionaryId,db.Tablestyle),
                Tuple.Create(KindLeader,db.MLeaderStyleDictionaryId,db.MLeaderstyle),Tuple.Create(KindMaterial,db.MaterialDictionaryId,ObjectId.Null)})
            {
                if(d.Item2.IsNull)continue;
                var dict=tr.GetObject(d.Item2,OpenMode.ForRead) as DBDictionary;if(dict==null)continue;
                foreach(DBDictionaryEntry entry in dict)
                {
                    if(entry.Value==d.Item3)continue;
                    if(String.Equals(entry.Key,"Standard",StringComparison.OrdinalIgnoreCase)||entry.Key=="Global"||entry.Key=="ByLayer"||entry.Key=="ByBlock")continue;
                    yield return Tuple.Create(d.Item1,entry.Value,entry.Key);
                }
            }
        }
        static List<Tuple<string,ObjectId,string>> Unused(Transaction tr,Database db,bool keepMrT,out int kept)
        {
            var all=Candidates(tr,db).ToList();
            var ids=new ObjectIdCollection(all.Select(x=>x.Item2).ToArray());
            db.Purge(ids);
            var free=new HashSet<ObjectId>(ids.Cast<ObjectId>());
            var unused=all.Where(x=>free.Contains(x.Item2)).ToList();
            kept=keepMrT?unused.Count(x=>DrawingCleanSettings.IsMrT(x.Item3)):0;
            if(keepMrT)unused=unused.Where(x=>!DrawingCleanSettings.IsMrT(x.Item3)).ToList();
            // Groups: PURGE removes the empty ones.
            var groups=tr.GetObject(db.GroupDictionaryId,OpenMode.ForRead) as DBDictionary;
            if(groups!=null)foreach(DBDictionaryEntry entry in groups)
            {
                var g=tr.GetObject(entry.Value,OpenMode.ForRead) as Group;
                if(g!=null&&g.NumEntities==0&&!(keepMrT&&DrawingCleanSettings.IsMrT(entry.Key)))unused.Add(Tuple.Create(KindGroup,entry.Value,entry.Key));
            }
            return unused;
        }
        static bool Blank(Entity e)
        {
            if(e is AttributeDefinition||e is AttributeReference)return false;
            var t=e as DBText;if(t!=null)return String.IsNullOrWhiteSpace(t.TextString);
            var m=e as MText;if(m!=null)return String.IsNullOrWhiteSpace(m.Text);
            return false;
        }
        // A zero-length polyline with width is a visible dot (OVERKILL and the zero-length purge would delete it).
        static bool Dot(Entity e)
        {
            var pl=e as Polyline;if(pl==null)return false;
            // Per-vertex widths only: ConstantWidth throws eInvalidInput when the widths vary.
            try
            {
                bool wide=Enumerable.Range(0,pl.NumberOfVertices).Any(i=>pl.GetStartWidthAt(i)>0||pl.GetEndWidthAt(i)>0);
                return wide&&pl.Length<=1e-9;
            }
            catch(Autodesk.AutoCAD.Runtime.Exception){return false;}
        }
        static bool ZeroLength(Entity e)
        {
            const double tol=1e-9;
            var line=e as Line;if(line!=null)return line.Length<=tol;
            var arc=e as Arc;if(arc!=null)return arc.Length<=tol;
            var curve=e as Curve;
            if(Dot(e))return false;
            if(curve is Polyline||curve is Polyline2d||curve is Polyline3d)
            {
                try{return curve.GetDistanceAtParameter(curve.EndParam)<=tol&&curve.StartPoint.DistanceTo(curve.EndPoint)<=tol;}
                catch(Autodesk.AutoCAD.Runtime.Exception){return false;}
            }
            return false;
        }
        // Zero-length geometry and empty text in model/paper space and named block definitions,
        // skipping xrefs, anonymous blocks (tables, dimensions, dynamic block copies rebuild
        // themselves) and locked layers.
        static List<Tuple<bool,ObjectId>> Litter(Transaction tr,Database db)
        {
            var list=new List<Tuple<bool,ObjectId>>();
            var bt=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
            foreach(ObjectId bid in bt)
            {
                var b=(BlockTableRecord)tr.GetObject(bid,OpenMode.ForRead);
                if(b.IsFromExternalReference||b.IsFromOverlayReference||b.IsDependent||(!b.IsLayout&&b.IsAnonymous))continue;
                foreach(ObjectId id in b)
                {
                    var e=tr.GetObject(id,OpenMode.ForRead) as Entity;if(e==null)continue;
                    bool zero=ZeroLength(e),blank=!zero&&Blank(e);if(!zero&&!blank)continue;
                    var layer=(LayerTableRecord)tr.GetObject(e.LayerId,OpenMode.ForRead);
                    if(layer.IsLocked)continue;
                    list.Add(Tuple.Create(zero,id));
                }
            }
            return list;
        }
        public static PurgePreview InspectPurge(Database db,bool keepMrT)
        {
            var p=new PurgePreview();
            using(var tr=db.TransactionManager.StartOpenCloseTransaction())
            {
                int kept;
                foreach(var g in Unused(tr,db,keepMrT,out kept).GroupBy(x=>x.Item1))p.Kinds[g.Key]=g.Count();
                p.KeptMrT=kept;
                var litter=Litter(tr,db);p.ZeroLength=litter.Count(x=>x.Item1);p.EmptyText=litter.Count(x=>!x.Item1);
            }
            return p;
        }
        // PURGE All, nested (repeated until nothing more is unused), plus Regapps, zero-length
        // geometry and empty text. Mr.T standard items are kept when keepMrT is set.
        public static PurgeResult Purge(Database db,bool keepMrT)
        {
            var r=new PurgeResult();
            using(var tr=db.TransactionManager.StartTransaction())
            {
                foreach(var x in Litter(tr,db))
                {
                    var e=(Entity)tr.GetObject(x.Item2,OpenMode.ForWrite);e.Erase();
                    if(x.Item1)r.ZeroLength++;else r.EmptyText++;
                }
                for(r.Passes=1;r.Passes<=20;r.Passes++)
                {
                    int kept;var unused=Unused(tr,db,keepMrT,out kept);
                    if(unused.Count==0)break;
                    int erased=0;
                    foreach(var x in unused)
                    {
                        try
                        {
                            var o=tr.GetObject(x.Item2,OpenMode.ForWrite);if(o.IsErased)continue;o.Erase();erased++;
                            int n;r.Kinds.TryGetValue(x.Item1,out n);r.Kinds[x.Item1]=n+1;r.Removed++;
                        }
                        catch(Autodesk.AutoCAD.Runtime.Exception){}
                    }
                    if(erased==0)break;
                }
                tr.Commit();
            }
            return r;
        }
    }
}
