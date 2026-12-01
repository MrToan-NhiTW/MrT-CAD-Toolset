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
using CoreApp=Autodesk.AutoCAD.ApplicationServices.Core.Application;
[assembly:CommandClass(typeof(CleanNativeRuntime))]
// Drawing Cleanup (MRTCLEAN, from 2.0.3.0) in AutoCAD Core Console: Z=0 + LINE→polyline, Lineweight ByLayer,
// OVERKILL, PURGE keeping the Mr.T standard, all undone by one UNDO.
public static class CleanNativeRuntime
{
    static void Check(bool ok,string text){if(!ok)throw new System.Exception(text);}
    static void Log(string text)
    {
        File.AppendAllLines(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),"CleanNative.txt"),new[]{text});
        var doc=CoreApp.DocumentManager.MdiActiveDocument;if(doc!=null)doc.Editor.WriteMessage("\n"+text+"\n");
    }
    static ObjectId[] Model(Database db)
    {
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
            return ((BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db),OpenMode.ForRead)).Cast<ObjectId>().ToArray();
    }
    static bool Has(Database db,Func<Transaction,ObjectId> table,string name)
    {
        // SymbolTable.Has also sees erased (purged) records, so look at the live ones.
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
            return ((SymbolTable)tr.GetObject(table(tr),OpenMode.ForRead)).Cast<ObjectId>().Any(id=>!id.IsErased&&String.Equals(((SymbolTableRecord)tr.GetObject(id,OpenMode.ForRead)).Name,name,StringComparison.OrdinalIgnoreCase));
    }
    static int Count<T>(Database db) where T:Entity
    {
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())return Model(db).Count(id=>tr.GetObject(id,OpenMode.ForRead) is T);
    }

    [CommandMethod("MRTCLEANSETUP",CommandFlags.Modal)]public static void Setup()
    {
        var db=HostApplicationServices.WorkingDatabase;
        try
        {
            using(var tr=db.TransactionManager.StartTransaction())
            {
                var layers=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForWrite);
                foreach(var n in new[]{"Unused A","Mr.T Chuẩn","Pipes"}){var l=new LayerTableRecord{Name=n};layers.Add(l);tr.AddNewlyCreatedDBObject(l,true);}
                var styles=(TextStyleTable)tr.GetObject(db.TextStyleTableId,OpenMode.ForWrite);
                var st=new TextStyleTableRecord{Name="UnusedStyle",FileName="arial.ttf"};styles.Add(st);tr.AddNewlyCreatedDBObject(st,true);
                var apps=(RegAppTable)tr.GetObject(db.RegAppTableId,OpenMode.ForWrite);
                var app=new RegAppTableRecord{Name="OLD_TEST_APP"};apps.Add(app);tr.AddNewlyCreatedDBObject(app,true);
                var blocks=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
                foreach(var n in new[]{"UNUSED_BLK","Mr.T_TEST"})
                {
                    var b=new BlockTableRecord{Name=n};blocks.Add(b);tr.AddNewlyCreatedDBObject(b,true);
                    // The unused block holds the only reference to layer "Unused A": nested purge.
                    var inner=new Line(Point3d.Origin,new Point3d(10,0,0));inner.SetDatabaseDefaults(db);if(n=="UNUSED_BLK")inner.Layer="Unused A";b.AppendEntity(inner);tr.AddNewlyCreatedDBObject(inner,true);
                }
                var ms=(BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db),OpenMode.ForWrite);
                Func<Entity,Entity> add=e=>{e.SetDatabaseDefaults(db);e.Layer="Pipes";ms.AppendEntity(e);tr.AddNewlyCreatedDBObject(e,true);return e;};
                add(new Line(new Point3d(0,0,5),new Point3d(100,0,5))).LineWeight=LineWeight.LineWeight050;
                add(new Line(new Point3d(0,50,0),new Point3d(100,50,0)));
                add(new Line(new Point3d(0,50,0),new Point3d(100,50,0)));                       // exact duplicate
                add(new Line(new Point3d(200,0,0),new Point3d(200,0,0)));                       // zero length
                add(new DBText{Position=new Point3d(0,-50,0),TextString=" ",Height=5});          // empty text
                add(new DBText{Position=new Point3d(0,-80,0),TextString="GIỮ",Height=5}).LineWeight=LineWeight.LineWeight030;
                var pl=new Polyline();pl.AddVertexAt(0,new Point2d(0,100),0,0,0);pl.AddVertexAt(1,new Point2d(100,100),0,0,0);pl.Elevation=3;
                add(pl).LineWeight=LineWeight.LineWeight030;
                var dot=new Polyline();dot.AddVertexAt(0,new Point2d(300,0),0,0,0);dot.AddVertexAt(1,new Point2d(300,0),0,0,0);dot.ConstantWidth=2;add(dot); // a visible dot, kept
                var taper=new Polyline();taper.AddVertexAt(0,new Point2d(0,200),0,0,5);taper.AddVertexAt(1,new Point2d(100,200),0,5,0);add(taper); // varying widths: ConstantWidth throws eInvalidInput
                tr.Commit();
            }
            Check(Model(db).Length==9,"Fixture has 9 objects in model space");
            Log("SETUP OK");
        }
        catch(System.Exception ex){Log("RESULT: FAIL setup — "+ex.Message);}
    }

    [CommandMethod("MRTCLEANRUN",CommandFlags.Modal)]public static void Run()
    {
        var doc=CoreApp.DocumentManager.MdiActiveDocument;var db=doc.Database;
        try
        {
            var ids=Model(db);
            var preview=CleanService.InspectPurge(db,true);
            Check(preview.ZeroLength==1&&preview.EmptyText==1&&preview.KeptMrT>=2&&preview.Kinds.ContainsKey("block")&&preview.Kinds.ContainsKey("Regapp")&&preview.Kinds.ContainsKey("kiểu chữ"),
                "Purge preview: zero-length, empty text, unused block/regapp/style, Mr.T kept — "+preview.Summary());
            Check(CleanService.LineweightTargets(db,ids).Count==3,"Three objects carry their own Lineweight");
            Dictionary<ObjectId,ObjectId[]> map;
            var plan=FlattenService.Inspect(db,ids);
            Check(FlattenService.Apply(db,plan,true,out map)==4,"Z=0 + LINE→polyline changes 3 lines and the raised polyline (zero-length line skipped)");
            ObjectId raised=plan.Lines.Single();
            using(var tr=db.TransactionManager.StartOpenCloseTransaction())
                Check(tr.GetObject(raised,OpenMode.ForRead) is Polyline&&!raised.IsErased,"The converted polyline keeps the LINE's ObjectId/handle");
            ids=Model(db);
            Check(CleanService.SetLineweightByLayer(db,ids)==3,"Three Lineweights go ByLayer");
            int removed=CleanService.Overkill(doc,Model(db));
            Check(removed>=1,"OVERKILL removes the duplicate line ("+removed+")");
            var purged=CleanService.Purge(db,true);
            Log("PURGE "+purged.Summary()+" in "+purged.Passes+" passes; OVERKILL removed "+removed);
            Log("RESULT: PASS — clean");
            After();
        }
        catch(System.Exception ex){Log("RESULT: FAIL run — "+ex.Message+" @ "+(ex.StackTrace??"").Replace(Environment.NewLine," | "));}
    }

    [CommandMethod("MRTCLEANCHECK",CommandFlags.Modal)]public static void After()
    {
        var db=HostApplicationServices.WorkingDatabase;
        try
        {
            using(var tr=db.TransactionManager.StartOpenCloseTransaction())
            {
                var all=Model(db).Select(id=>(Entity)tr.GetObject(id,OpenMode.ForRead)).ToList();
                Check(!all.OfType<Line>().Any(),"No LINE left: all became polylines");
                Check(all.OfType<Polyline>().All(p=>Math.Abs(p.Elevation)<1e-9),"Polylines sit on Z=0");
                Check(all.All(e=>e.LineWeight==LineWeight.ByLayer),"Every object has Lineweight ByLayer");
                Check(all.OfType<Polyline>().Count()==5,"Duplicate removed, zero-length line purged, width dot and tapered polyline kept: 5 polylines left ("+all.OfType<Polyline>().Count()+")");
                Check(all.OfType<DBText>().Count()==1,"Empty text purged, real text kept");
            }
            Check(!Has(db,tr=>db.LayerTableId,"Unused A")&&!Has(db,tr=>db.BlockTableId,"UNUSED_BLK")&&!Has(db,tr=>db.TextStyleTableId,"UnusedStyle")&&!Has(db,tr=>db.RegAppTableId,"OLD_TEST_APP"),
                "Unused layer (nested in an unused block), block, text style and regapp are purged: layer "+Has(db,tr=>db.LayerTableId,"Unused A")+" block "+Has(db,tr=>db.BlockTableId,"UNUSED_BLK")+" style "+Has(db,tr=>db.TextStyleTableId,"UnusedStyle")+" regapp "+Has(db,tr=>db.RegAppTableId,"OLD_TEST_APP"));
            Check(Has(db,tr=>db.LayerTableId,"Mr.T Chuẩn")&&Has(db,tr=>db.BlockTableId,"Mr.T_TEST")&&Has(db,tr=>db.LayerTableId,"Pipes"),"Mr.T standard items and used layers stay");
            Log("RESULT: PASS — after");
        }
        catch(System.Exception ex){Log("RESULT: FAIL after — "+ex.Message);}
    }

    [CommandMethod("MRTCLEANUNDOCHECK",CommandFlags.Modal)]public static void Undone()
    {
        var db=HostApplicationServices.WorkingDatabase;
        try
        {
            Check(Count<Line>(db)==4&&Model(db).Length==9,"UNDO brings back the 4 lines and all 9 objects ("+Count<Line>(db)+" / "+Model(db).Length+")");
            Check(Has(db,tr=>db.LayerTableId,"Unused A")&&Has(db,tr=>db.BlockTableId,"UNUSED_BLK")&&Has(db,tr=>db.RegAppTableId,"OLD_TEST_APP"),"UNDO brings back purged definitions");
            using(var tr=db.TransactionManager.StartOpenCloseTransaction())
                Check(Model(db).Select(id=>(Entity)tr.GetObject(id,OpenMode.ForRead)).Count(e=>e.LineWeight!=LineWeight.ByLayer)==3,"UNDO restores the Lineweights");
            Log("RESULT: PASS UNDO");
        }
        catch(System.Exception ex){Log("RESULT: FAIL UNDO — "+ex.Message);}
    }

    // Step 3 choices: Lineweight 0.00 mm, Global width 0 (tapered and constant width), dots kept.
    [CommandMethod("MRTCLEANWIDTH",CommandFlags.Modal)]public static void Widths()
    {
        var db=HostApplicationServices.WorkingDatabase;
        try
        {
            var ids=new List<ObjectId>();
            using(var tr=db.TransactionManager.StartTransaction())
            {
                var ms=(BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db),OpenMode.ForWrite);
                Func<Entity,Entity> add=e=>{e.SetDatabaseDefaults(db);ids.Add(ms.AppendEntity(e));tr.AddNewlyCreatedDBObject(e,true);return e;};
                var wide=new Polyline();wide.AddVertexAt(0,new Point2d(0,500),0,0,0);wide.AddVertexAt(1,new Point2d(100,500),0,0,0);wide.ConstantWidth=3;add(wide).LineWeight=LineWeight.LineWeight050;
                var taper=new Polyline();taper.AddVertexAt(0,new Point2d(0,520),0,0,5);taper.AddVertexAt(1,new Point2d(100,520),0,5,0);add(taper);
                var dot=new Polyline();dot.AddVertexAt(0,new Point2d(300,520),0,0,0);dot.AddVertexAt(1,new Point2d(300,520),0,0,0);dot.ConstantWidth=2;add(dot);
                add(new Line(new Point3d(0,540,0),new Point3d(100,540,0)));
                tr.Commit();
            }
            int dots;
            Check(CleanService.WidthTargets(db,ids,ObjectId.Null,out dots).Count==2&&dots==1,"Two polylines with width are found, the dot is kept");
            Check(CleanService.SetWidthZero(db,ids,ObjectId.Null)==2,"Both widths go to 0");
            Check(CleanService.LineweightTargets(db,ids,ObjectId.Null,LineWeight.LineWeight000).Count==4&&CleanService.SetLineweight(db,ids,ObjectId.Null,LineWeight.LineWeight000)==4,"Lineweight 0.00 mm is set on all four");
            using(var tr=db.TransactionManager.StartOpenCloseTransaction())
            {
                var all=ids.Select(id=>(Entity)tr.GetObject(id,OpenMode.ForRead)).ToList();
                var pls=all.OfType<Polyline>().ToList();
                Check(all.All(e=>e.LineWeight==LineWeight.LineWeight000),"Every object now has Lineweight 0.00 mm");
                Check(Enumerable.Range(0,2).All(i=>pls[0].GetStartWidthAt(i)==0&&pls[0].GetEndWidthAt(i)==0&&pls[1].GetStartWidthAt(i)==0&&pls[1].GetEndWidthAt(i)==0)&&pls[2].GetStartWidthAt(0)==2,"Constant and tapered widths are 0; the dot keeps width 2");
            }
            Log("RESULT: PASS — width");
        }
        catch(System.Exception ex){Log("RESULT: FAIL width — "+ex.Message);}
    }

    // Block Editor scope: objects of the block being edited are processed; elsewhere they are reported as "nằm trong block".
    [CommandMethod("MRTCLEANBLOCK",CommandFlags.Modal)]public static void BlockScope()
    {
        var db=HostApplicationServices.WorkingDatabase;
        try
        {
            ObjectId block;var inside=new List<ObjectId>();
            using(var tr=db.TransactionManager.StartTransaction())
            {
                var bt=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
                var b=new BlockTableRecord{Name="NEN_TEST"};block=bt.Add(b);tr.AddNewlyCreatedDBObject(b,true);
                foreach(var z in new[]{3.0,0.0})
                {
                    var l=new Line(new Point3d(0,z*10,z),new Point3d(50,z*10,z));l.SetDatabaseDefaults(db);l.LineWeight=LineWeight.LineWeight050;inside.Add(b.AppendEntity(l));tr.AddNewlyCreatedDBObject(l,true);
                }
                var ms=(BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db),OpenMode.ForWrite);
                var insert=new BlockReference(Point3d.Origin,block);insert.SetDatabaseDefaults(db);ms.AppendEntity(insert);tr.AddNewlyCreatedDBObject(insert,true);
                tr.Commit();
            }
            var outside=FlattenService.Inspect(db,inside);
            Check(outside.Changes(true)==0&&outside.Skipped.Count==2&&outside.Skipped.All(x=>x.EndsWith("nằm trong block")),"Outside the Block Editor, lines in a block are reported, not changed");
            var plan=FlattenService.Inspect(db,inside,block);
            Check(plan.Lines.Count==1&&plan.FlatLines.Count==1&&plan.Skipped.Count==0,"In the Block Editor scope both lines of the block are taken");
            Dictionary<ObjectId,ObjectId[]> map;Check(FlattenService.Apply(db,plan,true,out map)==2,"Both lines become polylines on Z=0");
            Check(CleanService.LineweightTargets(db,inside).Count==0&&CleanService.SetLineweightByLayer(db,inside,block)==2,"Lineweight inside the edited block goes ByLayer only in that scope");
            using(var tr=db.TransactionManager.StartOpenCloseTransaction())
            {
                var parts=((BlockTableRecord)tr.GetObject(block,OpenMode.ForRead)).Cast<ObjectId>().Select(id=>(Entity)tr.GetObject(id,OpenMode.ForRead)).ToList();
                Check(parts.Count==2&&parts.All(e=>e is Polyline&&Math.Abs(((Polyline)e).Elevation)<1e-9&&e.LineWeight==LineWeight.ByLayer)&&inside.All(id=>!id.IsErased),"The block now holds two flat ByLayer polylines with the original handles");
            }
            Log("RESULT: PASS — block");
        }
        catch(System.Exception ex){Log("RESULT: FAIL block — "+ex.Message);}
    }
}
