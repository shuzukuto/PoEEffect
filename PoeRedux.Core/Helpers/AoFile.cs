using System.Text;

namespace PoeRedux.Helpers;

/// <summary>
/// Text of .ao and .aoc files: nested blocks such as <c>client { AnimatedRender { ... } }</c>.
/// </summary>
internal static class AoFile
{
    /// <summary>
    /// Removes the sub-blocks of the top-level client block whose names are not in <paramref name="keep"/>.
    /// With <paramref name="leaveEmptyBlocks"/>, each removed block stays as an empty <c>Name {}</c>.
    /// </summary>
    public static string StripClientBlocks(string data, IReadOnlySet<string> keep, bool leaveEmptyBlocks) =>
        FilterClientBlocks(data, keep.Contains, leaveEmptyBlocks);

    /// <summary>
    /// Removes the sub-blocks of the top-level client block whose names are in <paramref name="remove"/>.
    /// With <paramref name="leaveEmptyBlocks"/>, each removed block stays as an empty <c>Name {}</c>.
    /// </summary>
    public static string RemoveClientBlocks(string data, IReadOnlySet<string> remove, bool leaveEmptyBlocks) =>
        FilterClientBlocks(data, name => !remove.Contains(name), leaveEmptyBlocks);

    /// <summary>
    /// Adds an <c>attached_object = "bone targetAoPath"</c> entry inside the top-level <c>AttachedAnimatedObject</c>
    /// block (or inserts a new block before <c>client</c> if none exists). Avoids duplicating an existing target path.
    /// </summary>
    public static string AddAttachedAnimatedObject(string data, string boneName, string targetAoPath)
    {
        if (data.Contains(targetAoPath, StringComparison.OrdinalIgnoreCase))
            return data;

        var newline = data.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var entryLine = $"\tattached_object = \"{boneName} {targetAoPath}\"";

        if (FindTopLevelBlock(data, "AttachedAnimatedObject", out int openBrace))
        {
            int closeBrace = FindMatchingBrace(data, openBrace);
            if (closeBrace > openBrace)
            {
                var beforeClose = data.AsSpan(openBrace + 1, closeBrace - openBrace - 1);
                var prefix = beforeClose.Trim().Length == 0 ? newline : (beforeClose.EndsWith("\n") ? "" : newline);
                return string.Concat(
                    data.AsSpan(0, closeBrace),
                    $"{prefix}{entryLine}{newline}",
                    data.AsSpan(closeBrace));
            }
        }

        var block = $"{newline}AttachedAnimatedObject{newline}{{{newline}{entryLine}{newline}}}{newline}";
        if (FindTopLevelBlock(data, "client", out int clientOpen))
        {
            int clientNameStart = data.LastIndexOf("client", clientOpen, StringComparison.Ordinal);
            if (clientNameStart >= 0)
                return string.Concat(data.AsSpan(0, clientNameStart), block, newline, data.AsSpan(clientNameStart));
        }

        return data + block;
    }

    private static string FilterClientBlocks(string data, Func<string, bool> shouldKeep, bool leaveEmptyBlocks)
    {
        // The client block must not be inside a string, comment or bracketed region.
        if (!FindTopLevelBlock(data, "client", out int clientOpenBrace))
            return data;

        int clientCloseBrace = FindMatchingBrace(data, clientOpenBrace);
        if (clientCloseBrace < 0)
            return data;

        string clientBody = data.Substring(clientOpenBrace + 1, clientCloseBrace - clientOpenBrace - 1);

        var result = new StringBuilder();
        int pos = 0;
        while (pos < clientBody.Length)
        {
            if (!FindNextSubBlock(clientBody, pos, out int nameStart, out string blockName, out int blockOpenBrace))
            {
                result.Append(clientBody.AsSpan(pos));
                break;
            }

            int blockCloseBrace = FindMatchingBrace(clientBody, blockOpenBrace);
            if (blockCloseBrace < 0)
            {
                // Unbalanced: keep the rest as it is.
                result.Append(clientBody.AsSpan(pos));
                break;
            }

            int blockEnd = blockCloseBrace + 1;

            // Text before this block: whitespace, comments and so on.
            result.Append(clientBody.AsSpan(pos, nameStart - pos));

            if (shouldKeep(blockName))
                result.Append(clientBody.AsSpan(nameStart, blockEnd - nameStart));
            else if (leaveEmptyBlocks)
                result.Append($"{blockName} {{}}");

            pos = blockEnd;
        }

        return string.Concat(
            data.AsSpan(0, clientOpenBrace + 1),
            result.ToString(),
            data.AsSpan(clientCloseBrace));
    }

    // Locates a top-level block by name, returning the index of its opening '{'.
    private static bool FindTopLevelBlock(string data, string blockName, out int openBrace)
    {
        int pos = 0;
        while (FindNextSubBlock(data, pos, out _, out string name, out int ob))
        {
            if (name == blockName)
            {
                openBrace = ob;
                return true;
            }
            int close = FindMatchingBrace(data, ob);
            if (close < 0) break;
            pos = close + 1;
        }
        openBrace = -1;
        return false;
    }

    // Finds the next "name { ... }" block starting at or after `from`.
    // Skips over strings, comments, and bracketed regions so identifiers inside
    // arrays like `foo = [ Bar { ... } ]` aren't treated as sub-blocks.
    private static bool FindNextSubBlock(string text, int from, out int nameStart, out string name, out int openBrace)
    {
        int i = from;
        while (i < text.Length)
        {
            char c = text[i];

            if (c == '"' || c == '[' ||
                (c == '/' && i + 1 < text.Length && (text[i + 1] == '/' || text[i + 1] == '*')))
            {
                i = SkipSyntax(text, i);
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                int idStart = i;
                int j = i + 1;
                while (j < text.Length && (char.IsLetterOrDigit(text[j]) || text[j] == '_'))
                    j++;

                // Skip whitespace after the identifier.
                int k = j;
                while (k < text.Length && char.IsWhiteSpace(text[k])) k++;

                if (k < text.Length && text[k] == '{')
                {
                    nameStart = idStart;
                    name = text[idStart..j];
                    openBrace = k;
                    return true;
                }

                i = j;
                continue;
            }

            i++;
        }

        nameStart = -1;
        name = string.Empty;
        openBrace = -1;
        return false;
    }

    private static int FindMatchingBrace(string text, int openIndex)
    {
        int depth = 1;
        int i = openIndex + 1;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '"' || c == '[' ||
                (c == '/' && i + 1 < text.Length && (text[i + 1] == '/' || text[i + 1] == '*')))
            {
                i = SkipSyntax(text, i);
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}')
            {
                depth--;
                if (depth == 0) return i;
            }
            i++;
        }
        return -1;
    }

    // Advances past a string literal, comment, or bracketed region starting at index i.
    // Returns the index AFTER the construct, or i+1 if no special construct.
    private static int SkipSyntax(string text, int i)
    {
        char c = text[i];

        // String literal "..."
        if (c == '"')
        {
            for (int j = i + 1; j < text.Length; j++)
            {
                if (text[j] == '\\' && j + 1 < text.Length) { j++; continue; }
                if (text[j] == '"') return j + 1;
            }
            return text.Length;
        }

        // Line comment //
        if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
        {
            int nl = text.IndexOf('\n', i + 2);
            return nl < 0 ? text.Length : nl + 1;
        }

        // Block comment /* */
        if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
        {
            int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
            return end < 0 ? text.Length : end + 2;
        }

        // Bracketed region [...] (may contain nested braces/brackets)
        if (c == '[')
        {
            int depth = 1;
            int j = i + 1;
            while (j < text.Length && depth > 0)
            {
                char cj = text[j];
                if (cj == '"' || cj == '/' && j + 1 < text.Length && (text[j + 1] == '/' || text[j + 1] == '*'))
                {
                    j = SkipSyntax(text, j);
                    continue;
                }
                if (cj == '[') depth++;
                else if (cj == ']') depth--;
                j++;
            }
            return j;
        }

        return i + 1;
    }
}
