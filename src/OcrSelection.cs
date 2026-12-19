using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DefuSnap
{
    // Each tile is one Unicode text element. Original line breaks are kept
    // independently of soft wraps, and are never part of mouse hit testing.
    internal sealed class OcrSelection
    {
        internal struct Row
        {
            public int First, Count, Number;
            public Row(int first, int count, int number) { First=first; Count=count; Number=number; }
        }
        readonly List<int> breaks = new List<int>();
        readonly List<int> offsets = new List<int>();
        readonly List<string> symbols = new List<string>();
        // The array holds exceptions to this default. Inverting changes no individual tiles.
        readonly bool[] chosen;
        bool inverted;
        public readonly string Text;
        int anchor=-1, last, total, pending;
        public int LineCount { get { return breaks.Count-1; } }
        public int Count { get { return symbols.Count; } }
        public int SelectedCount { get { return total+pending; } }
        public bool Dragging { get { return anchor>=0; } }
        public string this[int index] { get { return symbols[index]; } }
        public int Position(int index) { return offsets[index]; }

        public OcrSelection(string value)
        {
            string normalized = (value??"").Replace("\r\n","\n").Replace('\r','\n');
            Text=normalized.Replace("\n","\r\n");
            int pos=0;
            foreach (string line in normalized.Split('\n'))
            {
                breaks.Add(symbols.Count);
                var chars=StringInfo.GetTextElementEnumerator(line);
                while(chars.MoveNext())
                {
                    offsets.Add(pos+chars.ElementIndex);
                    symbols.Add(chars.GetTextElement());
                }
                pos+=line.Length+2;
            }
            breaks.Add(symbols.Count);
            chosen=new bool[symbols.Count];
        }

        public List<Row> Wrap(int columns)
        {
            var rows=new List<Row>();
            for(int i=0;i<LineCount;i++)
            {
                int start=breaks[i], end=breaks[i+1];
                for(int j=start; j<end || j==start; j+=Math.Max(1,columns))
                    rows.Add(new Row(j,Math.Min(columns,end-j),j==start ? i+1 : 0));
            }
            return rows;
        }

        public bool Selected(int i)
        {
            if(Dragging && i>=Math.Min(anchor,last) && i<=Math.Max(anchor,last))
                return chosen[anchor]==inverted;
            return chosen[i]!=inverted;
        }

        // Mouse movement previews a single added/erased span over earlier selections.
        // Moving back toward the anchor restores prior spans, even after crossing it.
        public void Begin(int index)
        {
            End();
            anchor=last=index;
            pending=chosen[index]!=inverted ? -1 : 1;
        }
        public void Extend(int index)
        {
            if(!Dragging || index==last)return;
            int step=index>last ? 1 : -1;
            while(last!=index)
            {
                int next=last+step;
                bool adding=Math.Abs(next-anchor)>Math.Abs(last-anchor);
                if(chosen[adding ? next : last]==chosen[anchor])
                    pending+=(chosen[anchor]!=inverted ? -1 : 1)*(adding ? 1 : -1);
                last=next;
            }
        }
        public void End()
        {
            if(!Dragging)return;
            bool state=!chosen[anchor];
            for(int j=Math.Min(anchor,last);j<=Math.Max(anchor,last);j++)chosen[j]=state;
            total+=pending; pending=0; anchor=-1;
        }
        public void SelectAll(bool state)
        {
            End();
            Array.Clear(chosen,0,Count);
            inverted=state;
            total=state ? Count : 0;
        }
        public void Invert()
        {
            End();
            inverted=!inverted;
            total=Count-total;
        }

        // Carry the previous selection through single-character corrections
        // and unchanged prefixes/suffixes of longer edits.
        public OcrSelection Edited(string value)
        {
            End();
            var next=new OcrSelection(value);
            int front=0,limit=Math.Min(Count,next.Count);
            while(front<limit && symbols[front]==next[front])front++;
            int back=0;
            while(back<limit-front && symbols[Count-back-1]==next[next.Count-back-1])back++;
            if(Count==next.Count)
            {
                next.inverted=inverted;next.total=total;
                Array.Copy(chosen,next.chosen,Count);
            }
            else
            {
                // Inserted text starts unselected, including after an inversion.
                for(int j=0;j<front;j++)next.chosen[j]=Selected(j);
                for(int j=0;j<back;j++)next.chosen[next.Count-1-j]=Selected(Count-1-j);
                foreach(bool selected in next.chosen)if(selected)next.total++;
            }
            return next;
        }

        public string SelectedText()
        {
            if(SelectedCount==0)return "";
            if(SelectedCount==Count)return Text;
            var output=new StringBuilder();
            int previous=-1;
            for(int line=0;line<LineCount;line++)
            {
                for(int j=breaks[line];j<breaks[line+1];j++)
                {
                    if(!Selected(j))continue;
                    if(previous>=0 && previous!=line)
                    {
                        output.AppendLine();
                        // Retain genuine blank lines, not skipped nonempty ones.
                        for(int k=previous+1;k<line;k++)
                            if(breaks[k]==breaks[k+1])output.AppendLine();
                    }
                    previous=line;
                    output.Append(symbols[j]);
                }
            }
            return output.ToString();
        }
    }
}
