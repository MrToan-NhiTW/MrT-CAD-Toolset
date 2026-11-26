using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using MedGas2024.Core;

namespace MedGas2024.UI
{
    // Room info card (MRTROOMINFO / Xem ID phòng): name, status and review chips, then grouped
    // fields (identity, display, trace). "Sửa trong Quản lý phòng" returns DialogResult.Yes.
    public sealed class RoomInfoForm:Form
    {
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static Label Chip(string text,Color back,Color fore)
        {
            return new Label{Text=text,AutoSize=true,BackColor=back,ForeColor=fore,Padding=new Padding(8,3,8,3),Margin=new Padding(0,0,6,0),Font=UiStyle.Emphasis(9)};
        }
        static void StatusColors(string status,out Color back,out Color fore)
        {
            switch(status??"")
            {
                case RoomCatalog.StatusSplit:back=Color.FromArgb(255,237,213);fore=Color.FromArgb(178,84,0);break;
                case RoomCatalog.StatusMerge:back=Color.FromArgb(237,231,250);fore=Color.FromArgb(102,63,166);break;
                case RoomCatalog.StatusKeep:back=Color.FromArgb(236,236,236);fore=Color.FromArgb(80,80,80);break;
                case RoomCatalog.StatusNotInExcel:case RoomCatalog.StatusPending:back=Color.FromArgb(253,228,228);fore=Color.FromArgb(176,32,32);break;
                default:back=UiTheme.AccentSoft;fore=UiTheme.AccentDark;break;
            }
        }
        // One titled card with label/value rows; empty values are skipped.
        static Control Card(string title,params string[] pairs)
        {
            var card=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowOnly,MinimumSize=new Size(584,0),ColumnCount=2,BackColor=UiTheme.Surface,Padding=new Padding(14,10,14,10),Margin=new Padding(0,0,0,10)};
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,190));card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            card.Paint+=(s,e)=>{using(var p=new Pen(UiTheme.Line))e.Graphics.DrawRectangle(p,0,0,card.Width-1,card.Height-1);using(var b=new SolidBrush(UiTheme.Accent))e.Graphics.FillRectangle(b,0,0,3,card.Height);};
            var head=new Label{Text=title.ToUpper(CultureInfo.CurrentCulture),AutoSize=true,ForeColor=UiTheme.AccentDark,Font=UiStyle.Emphasis(8.5f),Margin=new Padding(0,0,0,6)};
            card.Controls.Add(head,0,0);card.SetColumnSpan(head,2);
            for(int i=0;i+1<pairs.Length;i+=2)
            {
                if(String.IsNullOrWhiteSpace(pairs[i+1]))continue;
                card.Controls.Add(new Label{Text=pairs[i],AutoSize=true,ForeColor=UiTheme.Muted,Margin=new Padding(0,2,8,2)});
                card.Controls.Add(new Label{Text=pairs[i+1],AutoSize=true,ForeColor=UiTheme.Ink,MaximumSize=new Size(380,0),Margin=new Padding(0,2,0,2)});
            }
            return card;
        }
        static string Num(double v,string format){return v.ToString(format,Inv);}

        public RoomInfoForm(RoomInfoData info)
        {
            UiTheme.Attach(this);
            Text="Mr.T Thông tin phòng | "+(info.Handle??"");Font=UiStyle.Body();StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;ClientSize=new Size(660,800);
            var b=info.Block;var t=info.Tag;
            string name=b!=null?b.Name:(info.Text??"");
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(16,12,16,12),BackColor=UiTheme.Canvas};
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);
            var hero=new FlowLayoutPanel{FlowDirection=FlowDirection.TopDown,AutoSize=true,WrapContents=false,Dock=DockStyle.Fill,Margin=new Padding(0,0,0,10)};
            hero.Controls.Add(new Label{Text=String.IsNullOrWhiteSpace(name)?"(không có tên)":name,AutoSize=true,MaximumSize=new Size(600,0),Font=UiStyle.Emphasis(16),ForeColor=UiTheme.Ink,Margin=new Padding(0,0,0,6)});
            var chips=new FlowLayoutPanel{AutoSize=true,WrapContents=true,Margin=new Padding(0)};
            if(t==null&&b==null)chips.Controls.Add(Chip("Chưa có ID phòng Mr.T",Color.FromArgb(236,236,236),Color.FromArgb(80,80,80)));
            string status=b!=null?b.Status:t!=null?t.Status:null;
            if(!String.IsNullOrWhiteSpace(status)){Color back,fore;StatusColors(status,out back,out fore);chips.Controls.Add(Chip(status,back,fore));}
            if(b!=null)chips.Controls.Add(b.Checked?Chip("✓ Đã kiểm tra",Color.FromArgb(223,242,227),Color.FromArgb(22,120,52)):Chip("! Cần kiểm tra",Color.FromArgb(253,228,228),Color.FromArgb(176,32,32)));
            if(b!=null&&b.Attention!=null)chips.Controls.Add(Chip("Cần xử lý: "+b.Attention,Color.FromArgb(253,228,228),Color.FromArgb(176,32,32)));
            if(!String.IsNullOrWhiteSpace(info.Kind))chips.Controls.Add(Chip(info.Kind,Color.FromArgb(236,236,236),Color.FromArgb(80,80,80)));
            hero.Controls.Add(chips);root.Controls.Add(hero,0,0);
            var body=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=UiTheme.Canvas};
            var stack=new FlowLayoutPanel{FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,Dock=DockStyle.Top};
            Func<Control,Control> fit=c=>{c.Dock=DockStyle.None;return c;};
            if(b!=null||t!=null)
            {
                stack.Controls.Add(fit(Card("Định danh",
                    "Mã phòng (ID)",b!=null?b.Id:t.Id,
                    "Mã gốc",b!=null?b.Parent:t.Parent,
                    "Tên cũ (thẻ trên tường)",b!=null?b.OldName:t.OldName,
                    "Tên mới (Excel)",b!=null?b.NewName:t.NewName,
                    "Ghi chú",b!=null?b.Note:null,
                    "Đề xuất",b!=null?b.Advice:null)));
            }
            if(b!=null)
            {
                stack.Controls.Add(fit(Card("Hiển thị",
                    "Layer",b.Layer,"Text height",Num(b.Height,"0.###"),
                    "Max lines",b.Width>0?"— (Fixed width "+Num(b.Width,"0.###")+")":b.MaxLines==0?"0 (một dòng)":b.MaxLines.ToString(Inv),
                    "Width factor",Num(b.WidthFactor,"0.##"),"Frame",b.Frame+(b.Frame==RoomLabelStyle.FrameNone?"":" · Padding "+Num(b.Pad,"0.##")+" · Corner radius "+Num(b.Radius,"0.##")),
                    "Wipeout",b.Mask?"Có":"Không","Show plate",b.ShowPlate?"Có":"Không")));
            }
            else if(info.Layer!=null)stack.Controls.Add(fit(Card("Đối tượng","Layer",info.Layer,"Nội dung",info.Text)));
            if(t!=null)
            {
                stack.Controls.Add(fit(Card("Truy vết",
                    "Tên gốc khi gắn",t.Original,"Chữ lần cuối công cụ ghi",t.LastText,
                    "Đặt cho chữ cũ trong block",t.Source,"Handle",info.Handle,"Không gian",b!=null?b.Space:null)));
            }
            body.Controls.Add(stack);root.Controls.Add(body,0,1);
            var buttons=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,AutoSize=true,Dock=DockStyle.Fill,Margin=new Padding(0,8,0,0)};
            var close=new Button{Text="Đóng",AutoSize=true,DialogResult=DialogResult.Cancel};
            var copy=new Button{Text="Sao chép",AutoSize=true};
            var edit=new Button{Text="Sửa trong Quản lý phòng…",AutoSize=true,DialogResult=DialogResult.Yes,Enabled=b!=null};
            copy.Click+=delegate{try{Clipboard.SetText(info.Summary());copy.Text="Đã sao chép";}catch(Exception){}};
            buttons.Controls.Add(close);buttons.Controls.Add(edit);buttons.Controls.Add(copy);root.Controls.Add(buttons,0,2);
            AcceptButton=b!=null?(IButtonControl)edit:close;CancelButton=close;
        }
    }
}
