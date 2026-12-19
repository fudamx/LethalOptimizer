"""Regenerate the embedded dust sprite with blender --background --python Art/dust.py."""
import bpy
import numpy as np
from pathlib import Path

out = Path(__file__).resolve().parent
bpy.ops.wm.read_factory_settings(use_empty=True)


def texture(name, pixels):
    h, w, _ = pixels.shape
    image = bpy.data.images.new(name, w, h, alpha=True, is_data=True)
    image.alpha_mode = 'CHANNEL_PACKED'
    image.pixels.foreach_set(pixels.astype('f').ravel())
    image.filepath_raw = str(out / (name + '.png'))
    image.file_format = 'PNG'
    image.save()


y, x = np.mgrid[-15.5:16, -15.5:16] / 16
fleck = np.ones((32, 32, 4))
fleck[:, :, 3] = np.maximum(0, 1 - x*x - y*y)**2
texture('mote', fleck)
