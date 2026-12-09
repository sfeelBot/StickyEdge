using System;
using System.Collections.Generic;
using System.Linq;

namespace StickyEdge
{
    public static class NoteSearch
    {
        public static bool Matches(NoteData note, string query)
        {
            var fields = Fields(note).ToArray();
            return query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .All(term => fields.Any(field => field?.Contains(term, StringComparison.CurrentCultureIgnoreCase) == true));
        }

        private static IEnumerable<string?> Fields(NoteData note)
        {
            yield return note.Title;
            yield return note.Text;
            yield return note.SourceTitle;
            yield return note.SourceApplication;
            yield return note.SourceUrl;
            foreach (var item in note.Items) yield return item.Text;
            if (note.Attachments != null)
                foreach (var attachment in note.Attachments) yield return attachment.Name;
        }
    }
}
