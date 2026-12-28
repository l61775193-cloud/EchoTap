import unittest

from PIL import Image

import orb


class OrbTests(unittest.TestCase):
    def test_alpha_and_windows_pixel_order(self):
        image = orb.mark(74)
        self.assertEqual(image.getpixel((0, 0))[3], 0)
        self.assertEqual(image.getpixel((37, 37))[3], 255)
        self.assertGreater(len(set(image.getchannel("A").tobytes())), 32)
        raw = image.convert("RGBa").tobytes("raw", "BGRa")
        self.assertEqual(len(raw), 74 * 74 * 4)
        for i in range(0, len(raw), 4):
            self.assertLessEqual(max(raw[i:i+3]), raw[i+3])

    def test_timer_does_not_mutate_base(self):
        base = orb.mark(74, "#e0533d", "recording", 1)
        before = base.tobytes()
        timed = orb.frame(74, "#e0533d", "recording", 10, "123")
        self.assertNotEqual(before, timed.tobytes())
        self.assertEqual(before, base.tobytes())

    def test_icon_resolutions(self):
        with Image.open("echotap.ico") as icon:
            sizes = icon.ico.sizes()
            for n in (16, 24, 32, 48, 64, 128, 256):
                self.assertIn((n, n), sizes)
