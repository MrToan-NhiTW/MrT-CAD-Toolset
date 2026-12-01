using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MedGas2024.UI
{
    // Result of Drawing Cleanup (MRTCLEAN): one row per step (what changed, or why nothing did), what is left, and notes.
    public sealed class DrawingCleanReportForm:Form
    {
        public sealed class Row
        {
            public string Step,Result,Detail;public bool Changed,Warning;
            public Row(string step,string result,string detail,bool changed,bool warning=false){Step=step;Result=result;Detail=detail;Changed=changed;Warning=warning;}
        }
        public string Text2{get;private set;}
        public DrawingCleanReportForm(string scope,IList<Row> rows,IList<string> notes)
        {
            UiTheme.Attach(this);
            Text="Mr.T Drawing Cleanup — Kết quả | 2.0.3.4";Font=UiStyle.Body();StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;ClientSize=new Size(720,560);
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(16,12,16,12)};
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);
            root.Controls.Add(new Label{Text="Phạm vi: "+scope,AutoSize=true,MaximumSize=new Size(680,0),Margin=new Padding(0,0,0,8)},0,0);
            var list=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,AutoScroll=true,BackColor=UiTheme.Surface,Padding=new Padding(12,8,12,8)};
            list.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,210));list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach(var r in rows)
            {
                var color=r.Warning?Color.FromArgb(176,92,0):r.Changed?Color.FromArgb(16,124,16):UiTheme.Muted;
                list.Controls.Add(new Label{Text=(r.Warning?"! ":r.Changed?"✓ ":"– ")+r.Step,AutoSize=true,ForeColor=color,Font=UiStyle.Emphasis(10),Margin=new Padding(0,6,8,0)});
                list.Controls.Add(new Label{Text=r.Result,AutoSize=true,MaximumSize=new Size(440,0),ForeColor=UiTheme.Ink,Margin=new Padding(0,6,0,0)});
                if(!String.IsNullOrWhiteSpace(r.Detail))
                {
                    list.Controls.Add(new Label{AutoSize=true});
                    list.Controls.Add(new Label{Text=r.Detail,AutoSize=true,MaximumSize=new Size(440,0),ForeColor=UiTheme.Muted,Margin=new Padding(0,0,0,2)});
                }
            }
            foreach(var n in notes??new string[0])
            {
                var note=new Label{Text=n,AutoSize=true,MaximumSize=new Size(650,0),ForeColor=Color.FromArgb(176,92,0),Margin=new Padding(0,10,0,0)};
                list.Controls.Add(note);list.SetColumnSpan(note,2);
            }
            root.Controls.Add(list,0,1);
            Text2=String.Join(Environment.NewLine,new[]{"Phạm vi: "+scope}.Concat(rows.Select(r=>r.Step+": "+r.Result+(String.IsNullOrWhiteSpace(r.Detail)?"":" — "+r.Detail))).Concat(notes??new string[0]));
            var buttons=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,AutoSize=true,Dock=DockStyle.Fill,Margin=new Padding(0,8,0,0)};
            var close=new Button{Text="Đóng",AutoSize=true,DialogResult=DialogResult.OK};var copy=new Button{Text="Sao chép",AutoSize=true};
            copy.Click+=delegate{try{Clipboard.SetText(Text2);copy.Text="Đã sao chép";}catch(Exception){}};
            buttons.Controls.Add(close);buttons.Controls.Add(copy);root.Controls.Add(buttons,0,2);
            AcceptButton=close;CancelButton=close;
        }
    }
}
