"""Restarting a stopped game must not launch it indirectly through AppleScript."""
import unittest
from unittest import mock

from scripts import oni_target

TIMEOUT = 8
ENDPOINTS = ('local', 'mm')


class RestartIdempotenceTests(unittest.TestCase):
    def test_stopped_quit_does_not_send_os_commands_or_wait(self):
        for name in ENDPOINTS:
            with self.subTest(target=name):
                target = oni_target.Target(name)
                with (mock.patch.object(target, 'game_running', return_value=False),
                      mock.patch.object(oni_target.subprocess, 'run') as commands,
                      mock.patch.object(target, '_remote') as remote,
                      mock.patch.object(target, '_wait_for_game_state') as wait):
                    target.quit_game(TIMEOUT)
                commands.assert_not_called()
                remote.assert_not_called()
                wait.assert_not_called()

    def test_stopped_restart_opens_directly_without_a_delayed_quit(self):
        for name in ENDPOINTS:
            with self.subTest(target=name):
                target = oni_target.Target(name)
                with (mock.patch.object(target, 'game_running', return_value=False),
                      mock.patch.object(oni_target.subprocess, 'run') as commands,
                      mock.patch.object(target, '_remote') as remote,
                      mock.patch.object(target, '_wait_for_game_state') as stopped,
                      mock.patch.object(target, '_open_game') as launch,
                      mock.patch.object(target, '_restart_steam') as recycle,
                      mock.patch.object(target, '_try_wait_for_game_state', return_value=True) as running):
                    target.restart_game(TIMEOUT)
                commands.assert_not_called()
                remote.assert_not_called()
                stopped.assert_not_called()
                launch.assert_called_once_with()
                running.assert_called_once_with(True, TIMEOUT / 2)
                recycle.assert_not_called()

    def test_running_restart_stops_before_opening_again(self):
        for name in ENDPOINTS:
            with self.subTest(target=name):
                target = oni_target.Target(name)
                events = []
                with (mock.patch.object(target, 'game_running', return_value=True),
                      mock.patch.object(oni_target.subprocess, 'run', side_effect=lambda *a, **k: events.append('quit')),
                      mock.patch.object(target, '_remote', side_effect=lambda *a, **k: events.append('quit')),
                      mock.patch.object(target, '_wait_for_game_state', side_effect=lambda *a: events.append(('wait', a))),
                      mock.patch.object(target, '_open_game', side_effect=lambda: events.append('open')),
                      mock.patch.object(target, '_try_wait_for_game_state', side_effect=lambda *a: events.append(('running', a)) or True)):
                    target.restart_game(TIMEOUT)
                self.assertEqual(['quit', ('wait', (False, TIMEOUT)), 'open',
                                  ('running', (True, TIMEOUT / 2))], events)


if __name__ == '__main__':
    unittest.main()
