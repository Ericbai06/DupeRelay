"""Source routing and release boundary checks for the bounded live target reader."""
from pathlib import Path
import re
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
QUERY_ROOT = ROOT / 'ONI_Together/DebugTools/DebugMenu.AgentQueries.cs'
TARGET_QUERY = ROOT / 'ONI_Together/DebugTools/AgentControl/AgentToolTargetQuery.cs'
BOUNDARY = ROOT / 'ONI_Together/ProductionSourceBoundary.props'


class ToolTargetsRoutingTests(unittest.TestCase):
    def test_parameterized_query_is_dispatched_before_generic_no_args_rejection(self):
        source = QUERY_ROOT.read_text()
        route = source.find('"tool_targets"', source.index('Execute('))
        rejection = source.index('args.HasValues')
        self.assertGreaterEqual(route, 0, 'tool_targets has no dispatch')
        self.assertLess(route, rejection)
        names = source[source.index('Names ='):source.index('Execute(')]
        self.assertIn('"tool_targets"', names)
        self.assertRegex(source, r'AgentToolTargetQuery\.Execute\(request,\s*args\)')

    def test_target_reader_is_compiled_only_in_debug(self):
        source = TARGET_QUERY.read_text()
        self.assertTrue(source.lstrip().startswith('#if DEBUG'))
        self.assertTrue(source.rstrip().endswith('#endif'))
        tree = ET.parse(BOUNDARY)
        owners = [group for group in tree.getroot().findall('ItemGroup')
                  if any(item.attrib.get('Include') == 'DebugTools/AgentControl/**/*.cs'
                         for item in group.findall('Compile'))]
        self.assertEqual(1, len(owners))
        self.assertEqual("'$(Configuration)' == 'Debug'", owners[0].attrib['Condition'])

    def test_target_reader_does_not_invoke_gameplay_mutators(self):
        source = TARGET_QUERY.read_text()
        prohibited = r'\b(?:PlaceDig|TryPlace|OnDragTool|SetMasterPriority|Submit|KInstantiate)\s*\('
        self.assertIsNone(re.search(prohibited, source))


if __name__ == '__main__':
    unittest.main()
