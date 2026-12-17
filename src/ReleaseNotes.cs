using System;
using System.IO;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace ChatGPTQuota
{
    internal static class ReleaseNotes
    {
        internal static string Embedded()
        {
            using(var stream=typeof(ReleaseNotes).Assembly.GetManifestResourceStream("release-notes.md")) {
                if(stream==null) return "";
                using(var reader=new StreamReader(stream,Encoding.UTF8)) return Format(reader.ReadToEnd());
            }
        }

        // GitHub appends a hidden signature. Only the visible text belongs in the UI.
        internal static string Format(string body)
        {
            if(String.IsNullOrEmpty(body)) return "";
            int comment=body.IndexOf("<!--",StringComparison.Ordinal);
            if(comment>=0) body=body.Substring(0,comment);
            var text=new StringBuilder();
            foreach(var line in body.Replace("\0","").Replace("\r\n","\n").Replace('\r','\n').Split('\n')) {
                string row=line.Trim().TrimStart('#').TrimStart().Replace("**","").Replace("`","");
                if(row.StartsWith("- ",StringComparison.Ordinal) || row.StartsWith("* ",StringComparison.Ordinal))
                    row="• "+row.Substring(2);
                text.AppendLine(row);
                if(text.Length>8000) return text.ToString(0,8000).TrimEnd()+"…";
            }
            return text.ToString().Trim();
        }

        internal static string FromCache(string version,string value)
        {
            string prefix=version+"\n";
            return value!=null && value.StartsWith(prefix,StringComparison.Ordinal)
                ? Format(value.Substring(prefix.Length)) : "";
        }

        internal static TextBox AddBody(Form parent,string text,int x,int y,int width,int maxHeight,Font font)
        {
            var body=new TextBox {
                Multiline=true,ReadOnly=true,WordWrap=true,BorderStyle=BorderStyle.None,
                BackColor=parent.BackColor,ForeColor=parent.ForeColor,AccessibleName="更新日志",
                Text=String.IsNullOrWhiteSpace(text) ? "此版本未提供更新日志。" : text,
                Bounds=new Rectangle(x,y,width,maxHeight),Font=font
            };
            parent.Controls.Add(body);
            // Measure wrapped lines in the native control, keeping buttons on screen.
            int lines=body.GetLineFromCharIndex(body.TextLength-1)+1;
            int limit=Math.Max(2,maxHeight/font.Height);
            body.TabStop=lines>limit;
            if(lines>limit) body.ScrollBars=ScrollBars.Vertical;
            body.Height=Math.Min(lines,limit)*font.Height+3;
            body.Select(0,0);
            return body;
        }
    }
}
