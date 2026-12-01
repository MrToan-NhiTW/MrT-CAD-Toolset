using System;
using System.Drawing;
using System.Windows.Forms;
using MedGas2024.Core;

namespace MedGas2024.UI
{
    // Drawing Cleanup (MRTCLEAN, also MRTZ0PL): preview of the clean-up and the steps to run.
    // OK returns the chosen steps in Settings.
    public sealed class DrawingCleanForm:Form
    {
        public DrawingCleanSettings Settings{get;private set;}
        readonly CheckBox flatten,polyline,lineweight,width,overkill,purge,keep;
        readonly RadioButton byLayer,zero;
        readonly Button ok;
        static CheckBox Step(string text,bool on){return new CheckBox{Text=text,AutoSize=true,Checked=on,Margin=new Padding(0,6,0,0),Font=UiStyle.Emphasis(10)};}
        static CheckBox Option(string text,bool on){return new CheckBox{Text=text,AutoSize=true,Checked=on,Margin=new Padding(22,2,0,0)};}
        static Label Hint(string text,int indent=22){return new Label{Text=text,AutoSize=true,MaximumSize=new Size(620-indent,0),ForeColor=UiTheme.Muted,Margin=new Padding(indent,0,0,4)};}

        public DrawingCleanForm(DrawingCleanPreview preview,DrawingCleanSettings initial)
        {
            UiTheme.Attach(this);Settings=(initial??new DrawingCleanSettings()).Copy();preview=preview??new DrawingCleanPreview();
            Text="Mr.T Drawing Cleanup | 2.0.3.4";Font=UiStyle.Body();StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;ClientSize=new Size(700,700);
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(16,12,16,12)};
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);
            root.Controls.Add(new Label{Text="Phạm vi: "+preview.Scope,AutoSize=true,MaximumSize=new Size(660,0),Margin=new Padding(0,0,0,8)},0,0);
            var steps=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};
            flatten=Step("1. Đưa LINE / polyline về Z=0",Settings.Flatten);
            polyline=Step("2. Đổi LINE → polyline (giữ handle, Layer, màu, nét)",Settings.ToPolyline);
            var strokes=new Label{Text="3. Nét: Lineweight / Width",AutoSize=true,Font=UiStyle.Emphasis(10),Margin=new Padding(3,8,0,0)};
            lineweight=Option("Lineweight của đối tượng →",Settings.LineweightByLayer);
            byLayer=new RadioButton{Text="ByLayer (Layer quyết định độ dày nét)",AutoSize=true,Checked=!Settings.LineweightZero,Margin=new Padding(44,0,0,0)};
            zero=new RadioButton{Text="0.00 mm (nét mảnh nhất, cố định)",AutoSize=true,Checked=Settings.LineweightZero,Margin=new Padding(44,0,0,0)};
            var lineweightHint=Hint("",44);
            width=Option("Global width của polyline → 0",Settings.WidthZero);
            overkill=Step("4. OVERKILL — xóa đối tượng trùng, gộp đoạn chồng",Settings.Overkill);
            purge=Step("5. PURGE All — xóa định nghĩa không dùng (toàn bản vẽ)",Settings.Purge);
            keep=new CheckBox{Text="Giữ layer, linetype, block, kiểu chữ chuẩn Mr.T dù chưa dùng",AutoSize=true,Checked=Settings.KeepMrT,Margin=new Padding(22,2,0,4)};
            steps.Controls.AddRange(new Control[]{
                flatten,Hint(preview.Flatten),
                polyline,Hint("LINE đã phẳng và LINE vừa đưa về Z=0 thành LWPOLYLINE; không nối đường (dùng MRTJOIN sau)."),
                strokes,lineweight,byLayer,zero,lineweightHint,width,Hint(preview.Width,44),
                overkill,Hint("Chạy lệnh OVERKILL của AutoCAD trên mọi đối tượng trong phạm vi, theo tùy chọn OVERKILL đang đặt (dung sai, thuộc tính bỏ qua). Bỏ qua Layer khóa."),
                purge,keep,Hint(preview.PurgeBlocked??(preview.Purge+". Lặp lại đến khi hết (PURGE lồng nhau), gồm Regapps, đối tượng dài 0 và chữ rỗng."))});
            if(preview.PurgeBlocked!=null){purge.Checked=false;purge.Enabled=false;}
            root.Controls.Add(steps,0,1);
            var buttons=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,AutoSize=true,Dock=DockStyle.Fill,Margin=new Padding(0,8,0,0)};
            var cancel=new Button{Text="Hủy",AutoSize=true,DialogResult=DialogResult.Cancel};
            ok=new Button{Text="Áp dụng",AutoSize=true};
            var note=new Label{Text="Một lệnh UNDO hoàn tác toàn bộ.",AutoSize=true,ForeColor=UiTheme.Muted,Margin=new Padding(0,8,12,0)};
            buttons.Controls.Add(cancel);buttons.Controls.Add(ok);buttons.Controls.Add(note);root.Controls.Add(buttons,0,2);
            AcceptButton=ok;CancelButton=cancel;
            bool rememberedPurge=Settings.Purge;
            EventHandler sync=delegate{
                keep.Enabled=purge.Checked;byLayer.Enabled=zero.Enabled=lineweight.Checked;
                lineweightHint.Text=zero.Checked?preview.LineweightZero:preview.LineweightByLayer;
                ok.Enabled=flatten.Checked||polyline.Checked||lineweight.Checked||width.Checked||overkill.Checked||purge.Checked;};
            foreach(var c in new[]{flatten,polyline,lineweight,width,overkill,purge})c.CheckedChanged+=sync;
            byLayer.CheckedChanged+=sync;zero.CheckedChanged+=sync;sync(null,EventArgs.Empty);
            ok.Click+=delegate{
                Settings.Flatten=flatten.Checked;Settings.ToPolyline=polyline.Checked;
                Settings.LineweightByLayer=lineweight.Checked;Settings.LineweightZero=zero.Checked;Settings.WidthZero=width.Checked;
                Settings.Overkill=overkill.Checked;Settings.Purge=preview.PurgeBlocked!=null?rememberedPurge:purge.Checked;Settings.KeepMrT=keep.Checked;DialogResult=DialogResult.OK;};
        }
    }
}
