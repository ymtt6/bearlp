using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;
namespace bearlp
{
    internal sealed class TemplateEditHistory
    {
        private readonly List<LabelSpec> states = new List<LabelSpec>();
        private int position = -1;
        public bool CanUndo => position > 0;
        public bool CanRedo => position >= 0 && position < states.Count - 1;
        public void Reset(LabelSpec value)
        {
            states.Clear();
            position = -1;
            Record(value);
        }
        private static string Describe(LabelSpec value)
        {
            using (var writer = new StringWriter())
            {
                new XmlSerializer(typeof(LabelSpec)).Serialize(writer, value);
                return writer.ToString();
            }
        }
        public void Record(LabelSpec value)
        {
            if (value == null || (position >= 0 && Describe(states[position]) == Describe(value))) return;
            if (position + 1 < states.Count) states.RemoveRange(position + 1, states.Count - position - 1);
            states.Add(value.Clone());
            position++;
            if (states.Count > 100)
            {
                states.RemoveAt(0);
                position--;
            }
        }
        public LabelSpec Undo() { return CanUndo ? states[--position].Clone() : null; }
        public LabelSpec Redo() { return CanRedo ? states[++position].Clone() : null; }

        internal string[] CaptureDocumentNames()
        {
            return states.ConvertAll(value => value.GenericLayout?.Name).ToArray();
        }

        internal void RetitleDocument(string name)
        {
            foreach (var value in states) if (value.GenericLayout != null) value.GenericLayout.Name = name;
        }

        internal void RestoreDocumentNames(string[] names)
        {
            for (int i = 0; i < Math.Min(states.Count, names.Length); i++)
                if (states[i].GenericLayout != null) states[i].GenericLayout.Name = names[i];
        }
    }
}
