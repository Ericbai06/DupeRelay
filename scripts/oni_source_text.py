"""The one C# comment stripper the python contract suites share.

Negative source assertions -- "this identifier does not appear in the
production code" -- are only worth anything if the text they search has had its
comments taken out first, and this repository has been bitten from both
directions on the C# side already: first a doc comment quoting the very
identifier an assertion was proving absent, then a helper written to stop that
which blanked comments by *text* and so struck every ``//`` in the file. The C#
suites now share exactly one implementation, ``SourceCommentBlanking.cs``, and
``SourceCommentBlankingContractTests`` pins both its behaviour and the fact
that it is the only one.

The python suites carried thirteen inline copies of ``re.sub(r'//.*', '',
text)`` instead. That form is blind in two ways the C# one is not: it cannot
see a ``/* */`` block comment at all, and it treats a ``//`` inside a string
literal -- ``"https://..."`` is the obvious one -- as the start of a comment and
deletes the rest of the line, taking real code with it. Neither is reachable
from the DebugTools files these suites read today, which is exactly the shape a
latent defect has: harmless until the file it reads grows a URL constant or a
block comment, and then silently reading half a statement.

So there is one implementation here, and ``test_oni_source_text.py`` pins it
the way the C# one is pinned: the behaviour, and that no other file in
``scripts/`` carries a second stripper to get wrong on its own.
"""

# Blank rather than delete, character for character, newlines kept -- the same
# rule the C# side follows and for the same reasons. Line-oriented assertions
# and the `method(...)` slicing helpers report positions out of the stripped
# text, so a stripper that deleted comments would move every line after the
# first one; and blanking the `//` itself means a stripped comment cannot glue
# two identifiers together either.

_STRING_PREFIX = "@$"


def uncommented(source: str) -> str:
    """The same source with every comment blanked out, newlines kept.

    Comments go; string literals, verbatim strings, raw strings and character
    literals are left exactly where they were, including any ``//`` or ``/*``
    inside them.
    """
    blanked = list(source)
    index = 0
    length = len(source)
    while index < length:
        character = source[index]
        if character == "/" and source.startswith("//", index):
            index = _blank_to_end_of_line(source, blanked, index)
        elif character == "/" and source.startswith("/*", index):
            index = _blank_block_comment(source, blanked, index)
        elif character == '"' or (
            character in _STRING_PREFIX and _is_string_prefix(source, index)
        ):
            index = _skip_string(source, index)
        elif character == "'":
            index = _skip_character_literal(source, index)
        else:
            index += 1
    return "".join(blanked)


def _blank_to_end_of_line(source: str, blanked: list, index: int) -> int:
    while index < len(source) and source[index] not in "\r\n":
        blanked[index] = " "
        index += 1
    return index


def _blank_block_comment(source: str, blanked: list, index: int) -> int:
    # Runs to the closing marker, or to the end of the file if there is none:
    # an unterminated block comment is not code either.
    end = source.find("*/", index + 2)
    end = len(source) if end < 0 else end + 2
    for position in range(index, end):
        if source[position] not in "\r\n":
            blanked[position] = " "
    return end


def _is_string_prefix(source: str, index: int) -> bool:
    """True at the ``@`` or ``$`` of ``@"``, ``$"``, ``$@"`` or ``@$"``."""
    cursor = index
    while cursor < len(source) and source[cursor] in _STRING_PREFIX:
        cursor += 1
    return cursor < len(source) and source[cursor] == '"'


def _skip_string(source: str, index: int) -> int:
    verbatim = False
    while index < len(source) and source[index] in _STRING_PREFIX:
        verbatim = verbatim or source[index] == "@"
        index += 1
    # A raw string literal is fenced by three or more quotes and closed by the
    # same number, and nothing inside it escapes.
    fence = 0
    while index + fence < len(source) and source[index + fence] == '"':
        fence += 1
    if fence >= 3:
        close = source.find('"' * fence, index + fence)
        return len(source) if close < 0 else close + fence
    index += 1
    while index < len(source):
        if verbatim:
            if source[index] == '"':
                # A doubled quote is an escaped quote, not the end.
                if source.startswith('""', index):
                    index += 2
                    continue
                return index + 1
            index += 1
            continue
        if source[index] == "\\":
            index += 2
            continue
        if source[index] == '"':
            return index + 1
        # An unterminated ordinary string cannot cross a line, so treat the
        # newline as the end rather than swallowing the rest of the file.
        if source[index] == "\n":
            return index
        index += 1
    return index


def _skip_character_literal(source: str, index: int) -> int:
    index += 1
    while index < len(source):
        if source[index] == "\\":
            index += 2
            continue
        if source[index] == "'":
            return index + 1
        if source[index] == "\n":
            return index
        index += 1
    return index
