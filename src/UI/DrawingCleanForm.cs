using System;
using System.Drawing;
using System.Windows.Forms;
using MedGas2024.Core;

namespace MedGas2024.UI
{
    // MRTZ0PL (Z=0 + Polyline): preview of the drawing clean-up and the steps to run.
    // OK returns the chosen steps in Settings.
    public sealed class DrawingCleanForm:Form
    {
        public DrawingCleanSettings Settings{get;private set;}
        readonly CheckBox flatten,polyline,lineweight,overkill,purge,keep;
        readonly Button ok;
        static CheckBox Step(string text,bool on){return new CheckBox{Text=text,AutoSize=true,Checked=on,Margin=new Padding(0,6,0,0),Font=UiStyle.Emphasis(10)};}
        static Label Hint(string text){return new Label{Text=text,AutoSize=true,MaximumSize=new Size(600,0),ForeColor=UiTheme.Muted,Margin=new Padding(22,0,0,4)};}

        public DrawingCleanForm(string scope,string flattenSummary,string lineweightSummary,string purgeSummary,DrawingCleanSettings initial)
            :this(scope,flattenSummary,lineweightSummary,purgeSummary,initial,null){}
        // purgeBlocked: why PURGE cannot run now (Block Editor, REFEDIT); the remembered choice is kept.
        public DrawingCleanForm(string scope,string flattenSummary,string lineweightSummary,string purgeSummary,DrawingCleanSettings initial,string purgeBlocked)
        {
            UiTheme.Attach(this);Settings=(initial??new DrawingCleanSettings()).Copy();
            Text="Mr.T Làm sạch bản vẽ (Z=0 + Polyline) | 2.0.3.2";Font=UiStyle.Body();StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;ClientSize=new Size(680,640);
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(16,12,16,12)};
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);
            root.Controls.Add(new Label{Text="Phạm vi: "+scope,AutoSize=true,MaximumSize=new Size(640,0),Margin=new Padding(0,0,0,8)},0,0);
            var steps=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};
            flatten=Step("1. Đưa LINE / polyline về Z=0",Settings.Flatten);
            polyline=Step("2. Đổi LINE → polyline (giữ handle, Layer, màu, nét)",Settings.ToPolyline);
            lineweight=Step("3. Lineweight của đối tượng → ByLayer",Settings.LineweightByLayer);
            overkill=Step("4. OVERKILL — xóa đối tượng trùng, gộp đoạn chồng",Settings.Overkill);
            purge=Step("5. PURGE All — xóa định nghĩa không dùng (toàn bản vẽ)",Settings.Purge);
            keep=new CheckBox{Text="Giữ layer, linetype, block, kiểu chữ chuẩn Mr.T dù chưa dùng",AutoSize=true,Checked=Settings.KeepMrT,Margin=new Padding(22,2,0,4)};
            steps.Controls.AddRange(new Control[]{
                flatten,Hint(flattenSummary),
                polyline,Hint("LINE đã phẳng và LINE vừa đưa về Z=0 thành LWPOLYLINE; không nối đường (dùng MRTJOIN sau)."),
                lineweight,Hint(lineweightSummary),
                overkill,Hint("Chạy lệnh OVERKILL của AutoCAD trên mọi đối tượng trong phạm vi, theo tùy chọn OVERKILL đang đặt (dung sai, thuộc tính bỏ qua). Bỏ qua Layer khóa."),
                purge,keep,Hint(purgeBlocked??(purgeSummary+". Lặp lại đến khi hết (PURGE lồng nhau), gồm Regapps, đối tượng dài 0 và chữ rỗng."))});
            if(purgeBlocked!=null){purge.Checked=false;purge.Enabled=false;}
            root.Controls.Add(steps,0,1);
            var buttons=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,AutoSize=true,Dock=DockStyle.Fill,Margin=new Padding(0,8,0,0)};
            var cancel=new Button{Text="Hủy",AutoSize=true,DialogResult=DialogResult.Cancel};
            ok=new Button{Text="Áp dụng",AutoSize=true};
            var note=new Label{Text="Một lệnh UNDO hoàn tác toàn bộ.",AutoSize=true,ForeColor=UiTheme.Muted,Margin=new Padding(0,8,12,0)};
            buttons.Controls.Add(cancel);buttons.Controls.Add(ok);buttons.Controls.Add(note);root.Controls.Add(buttons,0,2);
            AcceptButton=ok;CancelButton=cancel;
            bool rememberedPurge=Settings.Purge;
            EventHandler sync=delegate{keep.Enabled=purge.Checked;ok.Enabled=flatten.Checked||polyline.Checked||lineweight.Checked||overkill.Checked||purge.Checked;};
            foreach(var c in new[]{flatten,polyline,lineweight,overkill,purge})c.CheckedChanged+=sync;sync(null,EventArgs.Empty);
            ok.Click+=delegate{
                Settings.Flatten=flatten.Checked;Settings.ToPolyline=polyline.Checked;Settings.LineweightByLayer=lineweight.Checked;
                Settings.Overkill=overkill.Checked;Settings.Purge=purgeBlocked!=null?rememberedPurge:purge.Checked;Settings.KeepMrT=keep.Checked;DialogResult=DialogResult.OK;};
        }
    }
}
