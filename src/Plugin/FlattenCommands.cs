using System;
using System.Collections.Generic;
using System.Linq;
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
        // Drawing Cleanup (MRTCLEAN; MRTZ0PL is the earlier name): (1) LINE/polyline to Z=0,
        // (2) LINE → LWPOLYLINE, (3) object Lineweight → ByLayer or 0.00 mm and/or polyline width → 0,
        // (4) OVERKILL, (5) PURGE All keeping the Mr.T standard. One preview window, one UNDO, and
        // always a result report. Inside the Block Editor the block being edited is the scope and PURGE is off.
        [CommandMethod("MRTCLEAN",CommandFlags.Modal|CommandFlags.UsePickSet)]
        public void DrawingCleanup(){FlattenToPolylines();}
        [CommandMethod("MRTZ0PL",CommandFlags.Modal|CommandFlags.UsePickSet)]
        public void FlattenToPolylines()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;string stage="chuẩn bị";
            try
            {
                var db=doc.Database;
                bool blockEditor=Convert.ToInt32(AcApp.GetSystemVariable("BLOCKEDITOR"))==1;
                string refedit=Convert.ToString(AcApp.GetSystemVariable("REFEDITNAME"));
                ObjectId space=blockEditor?db.CurrentSpaceId:PickSpace(doc),editing=ObjectId.Null;string where="không gian hiện tại";
                using(var tr=db.TransactionManager.StartOpenCloseTransaction())
                {
                    var btr=(BlockTableRecord)tr.GetObject(space,OpenMode.ForRead);
                    if(!btr.IsLayout){editing=space;where="block «"+btr.Name+"» đang sửa trong Block Editor";}
                    else if(!String.IsNullOrEmpty(refedit))where="không gian hiện tại, đang REFEDIT «"+refedit+"»";
                }
                string purgeBlocked=blockEditor?"PURGE tắt khi đang ở Block Editor. Lưu block (BSAVE), đóng Block Editor rồi chạy lại nếu cần PURGE.":
                    !String.IsNullOrEmpty(refedit)?"PURGE tắt khi đang REFEDIT. Lưu bằng REFCLOSE rồi chạy lại nếu cần PURGE.":null;
                var ids=Preselected(doc);bool whole=false;
                if(ids.Length==0)
                {
                    var answer=Win.MessageBox.Show("Phạm vi làm sạch trong "+where+":\r\nCó: mọi đối tượng\r\nKhông: tự chọn\r\nHủy: thoát","Mr.T Drawing Cleanup",Win.MessageBoxButtons.YesNoCancel,Win.MessageBoxIcon.Question);
                    if(answer==Win.DialogResult.Cancel){doc.Editor.WriteMessage("\nMr.T Drawing Cleanup: đã hủy, không thay đổi gì.\n");return;}
                    if(answer==Win.DialogResult.No)
                    {
                        var pick=doc.Editor.GetSelection(new PromptSelectionOptions{MessageForAdding="\nChọn đối tượng cần làm sạch: "});
                        if(pick.Status!=PromptStatus.OK){doc.Editor.WriteMessage("\nMr.T Drawing Cleanup: không chọn đối tượng nào, không thay đổi gì.\n");return;}
                        using(pick.Value)ids=pick.Value.GetObjectIds();
                    }
                    else{whole=true;ids=SpaceIds(db,space);}
                }
                string scope=(whole?"mọi đối tượng trong ":"đối tượng đã chọn trong ")+where+" — "+ids.Length+" đối tượng";
                var settingsPath=DrawingCleanSettings.DefaultPath;var settings=DrawingCleanSettings.Load(settingsPath);
                stage="xem trước Z=0";var plan=FlattenService.Inspect(db,ids,editing);
                stage="xem trước nét";var byLayer=CleanService.LineweightTargets(db,ids,editing,LineWeight.ByLayer).Count;
                var thin=CleanService.LineweightTargets(db,ids,editing,LineWeight.LineWeight000).Count;int dots;var wide=CleanService.WidthTargets(db,ids,editing,out dots).Count;
                stage="xem trước PURGE";var purge=purgeBlocked==null?CleanService.InspectPurge(db,settings.KeepMrT):null;stage="chọn bước";
                var preview=new DrawingCleanPreview{Scope=scope,Flatten=plan.Summary(false),PurgeBlocked=purgeBlocked,Purge=purge==null?"":"Lượt đầu: "+purge.Summary(),
                    LineweightByLayer=byLayer==0?"Mọi đối tượng trong phạm vi đã để Lineweight ByLayer.":byLayer+" đối tượng có Lineweight khác ByLayer sẽ về ByLayer. Bỏ qua Layer khóa.",
                    LineweightZero=thin==0?"Mọi đối tượng trong phạm vi đã để Lineweight 0.00 mm.":thin+" đối tượng sẽ đặt Lineweight 0.00 mm (cố định, không theo Layer). Bỏ qua Layer khóa.",
                    Width=(wide==0?"Không có polyline nào có width.":wide+" polyline có width sẽ về 0 (nét mảnh).")+(dots>0?" Giữ "+dots+" chấm (polyline dài 0 có width).":"")};
                using(var form=new DrawingCleanForm(preview,settings))
                {
                    if(AcApp.ShowModalDialog(form)!=Win.DialogResult.OK){doc.Editor.WriteMessage("\nMr.T Drawing Cleanup: đã hủy, không thay đổi gì.\n");return;}
                    settings=form.Settings;settings.Save(settingsPath);
                }
                var rows=new List<DrawingCleanReportForm.Row>();var notes=new List<string>();
                using(doc.LockDocument())
                {
                    if(settings.Flatten||settings.ToPolyline)
                    {
                        stage="Z=0 / LINE → polyline";var again=FlattenService.Inspect(db,ids,editing);
                        if(again.Changes(true)!=plan.Changes(true))throw new InvalidOperationException("Bản vẽ đã đổi sau xem trước; chạy lại MRTCLEAN.");
                        var work=again;
                        if(!settings.Flatten){work=new FlattenPlan();work.FlatLines.AddRange(again.FlatLines);}
                        Dictionary<ObjectId,ObjectId[]> replacements=null;
                        int n=work.Changes(settings.ToPolyline)==0?0:FlattenService.Apply(db,work,settings.ToPolyline,out replacements);
                        if(n>0){IsolationHost.RecordSplit(doc,replacements);ids=whole?SpaceIds(db,space):ids.Where(id=>!replacements.ContainsKey(id)).Concat(replacements.Values.SelectMany(v=>v)).ToArray();}
                        string step=(settings.Flatten?"Z=0":"")+(settings.Flatten&&settings.ToPolyline?" + ":"")+(settings.ToPolyline?"LINE → polyline":"");
                        int lines=settings.ToPolyline?work.Lines.Count+work.FlatLines.Count:0;
                        int raised=settings.Flatten?work.Lines.Count+work.Polylines.Count+work.Polylines2d.Count+work.Polylines3d.Count:0;
                        var parts=new List<string>();
                        if(settings.Flatten)parts.Add("đưa về Z=0: "+raised);
                        if(settings.ToPolyline)parts.Add("LINE đổi thành polyline: "+lines);
                        if(again.AlreadyFlat>0)parts.Add("polyline đã phẳng giữ nguyên: "+again.AlreadyFlat);
                        rows.Add(new DrawingCleanReportForm.Row(step,n==0?"Không có đường nào cần đổi.":"Đã đổi "+n+" đường.",String.Join("; ",parts),n>0));
                        if(again.Skipped.Count>0)
                        {
                            var reasons=again.Skipped.Select(x=>{int i=x.IndexOf(": ");return i<0?x:x.Substring(i+2);}).GroupBy(x=>x).OrderByDescending(g=>g.Count()).Select(g=>g.Count()+" × "+g.Key);
                            rows.Add(new DrawingCleanReportForm.Row("Bỏ qua",again.Skipped.Count+" đường không đổi.",String.Join("; ",reasons.Take(6)),false,true));
                            foreach(var s in again.Skipped)doc.Editor.WriteMessage("\nMr.T Z0 bỏ qua "+s);
                        }
                    }
                    if(settings.LineweightByLayer)
                    {
                        var target=settings.LineweightZero?LineWeight.LineWeight000:LineWeight.ByLayer;string name=settings.LineweightZero?"0.00 mm":"ByLayer";
                        stage="Lineweight → "+name;int n=CleanService.SetLineweight(db,ids,editing,target);
                        rows.Add(new DrawingCleanReportForm.Row("Lineweight → "+name,n==0?"Mọi đối tượng đã "+name+".":"Đã đổi "+n+" đối tượng.",null,n>0));
                    }
                    if(settings.WidthZero)
                    {
                        stage="Global width → 0";int kept;CleanService.WidthTargets(db,ids,editing,out kept);int n=CleanService.SetWidthZero(db,ids,editing);
                        rows.Add(new DrawingCleanReportForm.Row("Global width → 0",n==0?"Không có polyline nào có width.":"Đã đưa "+n+" polyline về width 0.",kept>0?"Giữ "+kept+" chấm (polyline dài 0 có width).":null,n>0));
                    }
                    if(settings.Overkill)
                    {
                        stage="OVERKILL";if(whole)ids=SpaceIds(db,space);
                        var beforeOverkill=new HashSet<ObjectId>(SpaceIds(db,space));
                        int n=CleanService.Overkill(doc,ids,editing);
                        // OVERKILL may write merged pieces as new objects (often LINE): keep them in scope.
                        var created=SpaceIds(db,space).Where(id=>!beforeOverkill.Contains(id)).ToArray();
                        ids=ids.Where(id=>!id.IsErased).Concat(created).ToArray();
                        string again=null;
                        if(settings.ToPolyline&&created.Length>0)
                        {
                            stage="LINE → polyline sau OVERKILL";var fresh=FlattenService.Inspect(db,created,editing);
                            var lines=new FlattenPlan();lines.FlatLines.AddRange(fresh.FlatLines);
                            if(lines.FlatLines.Count>0){Dictionary<ObjectId,ObjectId[]> map;FlattenService.Apply(db,lines,true,out map);again="OVERKILL tạo "+lines.FlatLines.Count+" LINE mới khi gộp; đã đổi tiếp thành polyline.";}
                        }
                        rows.Add(new DrawingCleanReportForm.Row("OVERKILL",n==0?"Không có đối tượng trùng / chồng.":"Đã xóa hoặc gộp "+n+" đối tượng.",again,n>0));
                    }
                    if(purgeBlocked!=null)rows.Add(new DrawingCleanReportForm.Row("PURGE","Không chạy.",purgeBlocked,false,true));
                    else if(settings.Purge)
                    {
                        stage="PURGE";var done=CleanService.Purge(db,settings.KeepMrT);int total=done.Removed+done.ZeroLength+done.EmptyText;
                        rows.Add(new DrawingCleanReportForm.Row("PURGE",total==0?"Không còn gì để xóa.":"Đã xóa: "+done.Summary()+".",settings.KeepMrT?"Giữ layer, linetype, block, kiểu chữ chuẩn Mr.T chưa dùng.":null,total>0));
                    }
                }
                // What is still left in the scope, so a step that changed nothing is easy to understand.
                stage="báo cáo";var left=FlattenService.Inspect(db,whole?SpaceIds(db,space):ids.Where(id=>!id.IsErased).ToArray(),editing);
                int leftLines=left.Lines.Count+left.FlatLines.Count,leftRaised=left.Lines.Count+left.Polylines.Count+left.Polylines2d.Count+left.Polylines3d.Count;
                rows.Add(new DrawingCleanReportForm.Row("Còn lại trong phạm vi",leftLines+" LINE; "+leftRaised+" đường lệch Z.",
                    left.Skipped.Count>0?left.Skipped.Count+" đường nằm trong block, Layer khóa hoặc không chiếu được.":null,false,leftRaised>0||left.Skipped.Count>0));
                if(!editing.IsNull)notes.Add("Đã sửa định nghĩa block trong Block Editor: bấm Save Block (BSAVE) rồi Close Block Editor để mọi bản chèn của block cập nhật. Đóng mà không lưu sẽ bỏ các thay đổi này.");
                if(left.Skipped.Any(x=>x.EndsWith("nằm trong block")))notes.Add("Có đường nằm trong block nên không đổi. Muốn đổi, mở block bằng BEDIT (Block Editor) rồi chạy lại Drawing Cleanup trong đó.");
                notes.Add("Dùng UNDO để hoàn tác toàn bộ.");
                doc.Editor.Regen();
                doc.Editor.WriteMessage("\nMr.T Drawing Cleanup: "+String.Join("; ",rows.Select(r=>r.Step+": "+r.Result))+"\n");
                using(var report=new DrawingCleanReportForm(scope,rows,notes))AcApp.ShowModalDialog(report);
            }
            catch(System.Exception ex)
            {
                // Name the step: a bare "eInvalidInput" does not say where it stopped. Steps already
                // applied in this run are undone with the command (one UNDO).
                doc.Editor.WriteMessage("\nMr.T Drawing Cleanup lỗi ở bước "+stage+": "+ex+"\n");
                Report(doc,new InvalidOperationException("Lỗi ở bước "+stage+": "+ex.Message+Environment.NewLine+"Chi tiết ghi ở dòng lệnh (F2). Các bước trước đó trong lần chạy này có thể đã áp dụng: dùng UNDO nếu cần.",ex));
            }
        }
        static ObjectId[] SpaceIds(Database db,ObjectId space)
        {
            var list=new List<ObjectId>();
            using(var tr=db.TransactionManager.StartOpenCloseTransaction()){var btr=(BlockTableRecord)tr.GetObject(space,OpenMode.ForRead);foreach(ObjectId id in btr)list.Add(id);}
            return list.ToArray();
        }
    }
}
