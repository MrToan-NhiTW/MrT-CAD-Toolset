using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using MedGas2024.Core;
using MedGas2024.Engine;
using MedGas2024.UI;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Win=System.Windows.Forms;
namespace MedGas2024.Plugin
{
    public sealed partial class Commands
    {
        // Z=0 + Polyline, the drawing clean-up (2.0.3.0): (1) LINE/polyline to Z=0, (2) LINE → LWPOLYLINE,
        // (3) object Lineweight → ByLayer, (4) OVERKILL, (5) PURGE All keeping the Mr.T standard.
        // One preview window, one UNDO.
        [CommandMethod("MRTZ0PL",CommandFlags.Modal|CommandFlags.UsePickSet)]
        public void FlattenToPolylines()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;
            try
            {
                var ids=Preselected(doc);bool whole=false;string scope;ObjectId space=PickSpace(doc);
                if(ids.Length==0)
                {
                    var answer=Win.MessageBox.Show("Phạm vi làm sạch trong không gian hiện tại:\r\nCó: mọi đối tượng\r\nKhông: tự chọn\r\nHủy: thoát","Mr.T Z=0 + Polyline",Win.MessageBoxButtons.YesNoCancel,Win.MessageBoxIcon.Question);
                    if(answer==Win.DialogResult.Cancel)return;
                    if(answer==Win.DialogResult.No){var pick=doc.Editor.GetSelection(new PromptSelectionOptions{MessageForAdding="\nChọn đối tượng cần làm sạch: "});if(pick.Status!=PromptStatus.OK)return;using(pick.Value)ids=pick.Value.GetObjectIds();}
                    else{whole=true;ids=SpaceIds(doc.Database,space);}
                }
                scope=whole?"mọi đối tượng trong không gian hiện tại ("+ids.Length+")":ids.Length+" đối tượng đã chọn";
                var settingsPath=DrawingCleanSettings.DefaultPath;var settings=DrawingCleanSettings.Load(settingsPath);
                var plan=FlattenService.Inspect(doc.Database,ids);
                var weights=CleanService.LineweightTargets(doc.Database,ids);
                var purge=CleanService.InspectPurge(doc.Database,settings.KeepMrT);
                string weightText=weights.Count==0?"Mọi đối tượng trong phạm vi đã để Lineweight ByLayer.":weights.Count+" đối tượng có Lineweight riêng sẽ về ByLayer (Layer quyết định độ dày nét). Bỏ qua Layer khóa.";
                using(var form=new DrawingCleanForm(scope,plan.Summary(false),weightText,"Lượt đầu: "+purge.Summary(),settings))
                {
                    if(AcApp.ShowModalDialog(form)!=Win.DialogResult.OK)return;
                    settings=form.Settings;settings.Save(settingsPath);
                }
                var report=new List<string>();
                using(doc.LockDocument())
                {
                    if(settings.Flatten||settings.ToPolyline)
                    {
                        var again=FlattenService.Inspect(doc.Database,ids);
                        if(again.Changes(true)!=plan.Changes(true))throw new InvalidOperationException("Bản vẽ đã đổi sau xem trước; chạy lại MRTZ0PL.");
                        var work=again;
                        if(!settings.Flatten){work=new FlattenPlan();work.FlatLines.AddRange(again.FlatLines);}
                        Dictionary<ObjectId,ObjectId[]> replacements=null;
                        int n=work.Changes(settings.ToPolyline)==0?0:FlattenService.Apply(doc.Database,work,settings.ToPolyline,out replacements);
                        if(n>0){IsolationHost.RecordSplit(doc,replacements);ids=whole?SpaceIds(doc.Database,space):ids.Where(id=>!replacements.ContainsKey(id)).Concat(replacements.Values.SelectMany(v=>v)).ToArray();}
                        report.Add((settings.Flatten?"Z=0":"")+(settings.Flatten&&settings.ToPolyline?" + ":"")+(settings.ToPolyline?"LINE→polyline":"")+": "+n+" đường"+(again.Skipped.Count>0?" (bỏ qua "+again.Skipped.Count+")":""));
                        foreach(var s in again.Skipped)doc.Editor.WriteMessage("\nMr.T Z0 bỏ qua "+s);
                    }
                    if(settings.LineweightByLayer)report.Add("Lineweight → ByLayer: "+CleanService.SetLineweightByLayer(doc.Database,ids)+" đối tượng");
                    if(settings.Overkill)
                    {
                        if(whole)ids=SpaceIds(doc.Database,space);
                        report.Add("OVERKILL: xóa/gộp "+CleanService.Overkill(doc,ids)+" đối tượng");
                    }
                    if(settings.Purge){var done=CleanService.Purge(doc.Database,settings.KeepMrT);report.Add("PURGE: "+done.Summary()+(settings.KeepMrT?" (giữ chuẩn Mr.T)":""));}
                }
                doc.Editor.Regen();
                string message=String.Join("\r\n",report);
                doc.Editor.WriteMessage("\nMr.T làm sạch bản vẽ: "+String.Join("; ",report)+". Dùng UNDO để hoàn tác.\n");
                Win.MessageBox.Show(message+"\r\n\r\nDùng UNDO để hoàn tác.","Mr.T Z=0 + Polyline");
            }
            catch(System.Exception ex){Report(doc,ex);}
        }
        static ObjectId[] SpaceIds(Database db,ObjectId space)
        {
            var list=new List<ObjectId>();
            using(var tr=db.TransactionManager.StartOpenCloseTransaction()){var btr=(BlockTableRecord)tr.GetObject(space,OpenMode.ForRead);foreach(ObjectId id in btr)list.Add(id);}
            return list.ToArray();
        }
    }
}
