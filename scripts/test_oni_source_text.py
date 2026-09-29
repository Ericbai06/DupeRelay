"""Pins the shared python comment stripper, and pins that it is shared.

The C# side has been bitten from both directions and now carries exactly one
implementation with a suite that pins its uniqueness. The python side carried
thirteen inline copies of ``re.sub(r'//.*', '', text)``, which is blind to a
``/* */`` block comment and treats a ``//`` inside a string literal as the start
of a comment -- deleting the rest of the line, and the code on it. Both are
latent rather than live against today's DebugTools files, which is precisely
why a copy that can drift is the thing to remove: the defect arrives with the
next URL constant or the next block comment, in a file nobody was editing.

So two things are pinned here: the behaviour, and that there is exactly one
implementation left to get wrong.
"""
import ast
from pathlib import Path
import unittest

from scripts.oni_source_text import uncommented

SCRIPTS = Path(__file__).resolve().parent

# A file shaped like the ones that break the naive form. Built here rather than
# read off disk on purpose: pointing this at a real probe file would make the
# pin depend on that file keeping a URL constant and a block comment, neither
# of which anyone editing it would know to preserve.
FIXTURE = '''\
#if DEBUG
namespace Probe
{
    /// <summary>
    /// Captures a band without ever calling CanonicalSessionWindow.
    /// </summary>
    internal static class Sample
    {
        // A note about the cadence, followed by a bare separator line.
        //
        internal const string Root = "https://example.invalid/api"; // note
        internal const char Separator = ':';
        internal const string Quoted = "a \\" // not a comment";
        internal const string Verbatim = @"C:\\x // still not a comment";

        /* A block comment naming ComputeStateHash
           over two lines. */
        internal static int Offer(int cell) => cell + 1;
    }
}
#endif
'''


class SharedStripperTests(unittest.TestCase):
    def setUp(self):
        self.stripped = uncommented(FIXTURE)

    def test_every_identifier_that_lives_only_in_a_comment_is_gone(self):
        """A negative assertion reading this must not match prose."""
        for identifier in ('CanonicalSessionWindow', 'ComputeStateHash',
                           'cadence', 'separator line', 'note'):
            self.assertNotIn(identifier, self.stripped)
        self.assertNotIn('/*', self.stripped)

    def test_a_block_comment_is_blanked_and_the_naive_form_cannot(self):
        """`re.sub(r'//.*', ...)` cannot see /* */ at all.

        The identifier check above covers the content; this covers the shape,
        because a stripper that removed the first line of a block comment and
        left the second would pass the content check on a one-line comment and
        fail on every real one.
        """
        self.assertNotIn('over two lines', self.stripped)
        self.assertIn('=> cell + 1;', self.stripped)

    def test_a_double_slash_inside_a_string_literal_is_not_a_comment(self):
        """This is the half that silently deletes code.

        `re.sub(r'//.*', '', ...)` cuts `"https://example.invalid/api";` after
        the `https:` and takes the rest of the statement with it, so an
        assertion reading the stripped text stops seeing real code -- and
        reports the code as absent rather than reporting an error.
        """
        self.assertIn('"https://example.invalid/api"', self.stripped)
        self.assertIn('Root', self.stripped)
        self.assertIn('Separator = \':\'', self.stripped)
        self.assertIn('a \\" // not a comment', self.stripped)
        self.assertIn(r'@"C:\x // still not a comment"', self.stripped)

    def test_nothing_moves(self):
        """Line-oriented assertions read positions out of the stripped text."""
        self.assertEqual(len(FIXTURE), len(self.stripped))
        self.assertEqual(FIXTURE.count('\n'), self.stripped.count('\n'))
        before = FIXTURE.split('\n')
        after = self.stripped.split('\n')
        comment = next(index for index, line in enumerate(before)
                       if 'about the cadence' in line)
        self.assertEqual('', after[comment].strip())
        code = next(index for index, line in enumerate(before)
                    if 'Offer' in line)
        self.assertEqual(before[code], after[code])

    def test_a_raw_string_literal_survives_whole(self):
        """C# raw strings escape nothing, so a quote inside one is content."""
        source = 'var s = """he said "//" and /* */ """; // gone\n'
        stripped = uncommented(source)
        self.assertIn('"""he said "//" and /* */ """', stripped)
        self.assertNotIn('gone', stripped)

    def test_an_unterminated_comment_does_not_run_away(self):
        """A file that ends inside a comment is still a file."""
        for source in ('int x;/*', '// note\n', 'var s = "unclosed\nint y;\n'):
            stripped = uncommented(source)
            self.assertEqual(len(source), len(stripped))
            self.assertNotIn('/*', stripped)
        self.assertEqual('int x;', uncommented('int x;/*').rstrip())
        self.assertEqual('', uncommented('// note\n').strip())
        # An ordinary string literal cannot cross a line, so an unterminated
        # one must not swallow the rest of the file as string content.
        self.assertIn('int y;', uncommented('var s = "unclosed\nint y; // x\n'))
        self.assertNotIn('// x', uncommented('var s = "unclosed\nint y; // x\n'))


def strippers(source: str) -> list:
    """Every call in `source` that strips C# comments by hand.

    Read off the syntax tree rather than off the text, because the text of
    every file here -- this one included -- describes the form it forbids, and
    a scanner that matched prose would name its own documentation.
    """
    found = []
    for node in ast.walk(ast.parse(source)):
        if not isinstance(node, ast.Call) or not node.args:
            continue
        called = (node.func.attr if isinstance(node.func, ast.Attribute)
                  else getattr(node.func, 'id', ''))
        if called not in ('sub', 'replace', 'split', 'match', 'search'):
            continue
        pattern = node.args[0]
        if (isinstance(pattern, ast.Constant)
                and isinstance(pattern.value, str)
                and ('/' + '/' in pattern.value
                     or '/' + r'\*' in pattern.value)):
            found.append(called)
    return found


class ThereIsExactlyOneStripperTests(unittest.TestCase):
    """No suite carries a second stripper it could get wrong on its own.

    This is the pin the C# side lacked through two separate fixes: both fixed a
    copy in place while every other copy stayed broken, and the by-text form
    was still in two suites afterwards. Anything that strips C# comments
    belongs in oni_source_text.py.
    """

    ALLOWED = 'oni_source_text.py'

    def test_no_suite_carries_its_own_stripper(self):
        carriers = sorted(
            path.name
            for path in SCRIPTS.glob('*.py')
            if path.name != self.ALLOWED and strippers(path.read_text())
        )
        self.assertEqual(
            [], carriers,
            'these files strip C# comments by hand: ' + ', '.join(carriers)
            + '. The inline form is blind to block comments and treats a // '
            + 'inside a string literal as the start of one, deleting the code '
            + 'after it; import uncommented from scripts.oni_source_text.')

    def test_the_scanner_sees_the_form_it_forbids(self):
        """A pin whose scanner matches nothing passes for ever."""
        slashes = '/' + '/'
        for written in ("code = re.sub(r'" + slashes + ".*', '', text)",
                        'code = text.replace("' + slashes + '", "")',
                        "head = text.split('" + slashes + "')[0]",
                        r"code = re.sub(r'/\*.*?\*/', '', text, flags=re.S)"):
            self.assertTrue(strippers(written),
                            'the scanner cannot see: ' + written)
        for allowed in ('code = uncommented(text)',
                        "rate = re.sub(r'SIM_', '', name)",
                        'parts = path.split("/")'):
            self.assertFalse(strippers(allowed),
                             'the scanner over-matches: ' + allowed)

    def test_the_suites_that_carried_the_copies_use_the_shared_one(self):
        """The three files the thirteen copies lived in."""
        for name in ('test_oni_bucket_layout_contract.py',
                     'test_oni_cell_sample_watch_contract.py',
                     'test_oni_solid_write_trace_contract.py'):
            source = (SCRIPTS / name).read_text()
            self.assertIn('from scripts.oni_source_text import uncommented',
                          source, name + ' no longer shares the stripper')


if __name__ == '__main__':
    unittest.main()
