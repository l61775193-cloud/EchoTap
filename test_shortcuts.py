import ctypes
import unittest
from unittest.mock import patch

import app


class ShortcutTests(unittest.TestCase):
    def setUp(self):
        self.mouse = app.MouseSideButtonTrigger()
        self.mouse.set_button(2)
        fake = patch.object(app, "user32")
        self.win = fake.start()
        self.addCleanup(fake.stop)
        self.win.CallNextHookEx.return_value = 0
        self.win.GetAsyncKeyState.return_value = 0
        self.win.GetClipboardSequenceNumber.return_value = 37
        self.win.GetForegroundWindow.return_value = 100
        self.win.SendInput.return_value = 4
        self.target = (100, 22, 105)

    def click(self, number, up=False):
        event = app.MSLLHOOKSTRUCT()
        event.mouseData = number << 16
        return self.mouse._callback(0, app.WM_XBUTTONUP if up else app.WM_XBUTTONDOWN,
                                    ctypes.addressof(event))

    def test_button_one_untouched(self):
        self.assertEqual((self.click(1), self.click(1, True)), (0, 0))
        self.assertFalse(self.mouse.pressed.is_set())

    def test_button_two_and_bounce(self):
        self.assertEqual(self.click(2), 1)
        self.assertTrue(self.mouse.pressed.is_set())
        self.mouse.pressed.clear()
        self.assertEqual(self.click(2, True), 1)
        self.assertEqual(self.click(2), 1)
        self.assertFalse(self.mouse.pressed.is_set())
        self.assertEqual(self.click(2, True), 1)

    def test_shift_passes_both_events(self):
        self.win.GetAsyncKeyState.return_value = 0x8000
        self.assertEqual(self.click(2), 0)
        self.win.GetAsyncKeyState.return_value = 0
        self.assertEqual(self.click(2, True), 0)
        self.assertFalse(self.mouse.pressed.is_set())

    def test_paste_only_once_without_enter(self):
        with patch.object(app, "chat_target", return_value=self.target):
            self.assertTrue(app.paste_recording(self.target, 37))
        self.win.SendInput.assert_called_once()
        keys = self.win.SendInput.call_args.args[1]
        self.assertEqual([(k.u.ki.wVk, k.u.ki.dwFlags) for k in keys],
                         [(17, 0), (86, 0), (86, 2), (17, 2)])

    def test_unsafe_paste_skipped(self):
        with patch.object(app, "chat_target", return_value=self.target):
            for target in (None, (101, 22, 105), (100, 22, 106), (100, 21, 105)):
                self.assertFalse(app.paste_recording(target, 37))
            self.assertFalse(app.paste_recording(self.target, 38))
            self.win.GetAsyncKeyState.return_value = 0x8000
            self.assertFalse(app.paste_recording(self.target, 37))
            self.win.GetAsyncKeyState.return_value = 0
            self.win.GetForegroundWindow.return_value = 123
            self.assertFalse(app.paste_recording(self.target, 37))
        self.win.SendInput.assert_not_called()


if __name__ == "__main__":
    unittest.main()
