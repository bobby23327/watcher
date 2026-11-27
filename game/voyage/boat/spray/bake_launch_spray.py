"""Bake the workboat's shearing water and slap crowns from moving water parcels."""

from pathlib import Path
import sys

import numpy as np
from PIL import Image


REPOSITORY = Path(__file__).resolve().parents[4]
sys.path.insert(0, str(REPOSITORY / "world/weather/shore_impact/authoring"))
from bake_shore_spray import SurgeProfile, launch_surge, render_atlases, visible_surge_parcels


FRAME_SECONDS = 0.078
ATLAS_COVERAGE = 0.96
VARIANT_COLUMNS = 2
SHOULDER = SurgeProfile(6203, 0.99, 0.58, 8.9, 1.45, 0.27, -0.13, 0.33, 5, 1.30, 0.05, 0.42)
SLAP_CROWN = SurgeProfile(6419, 1.13, 0.71, 10.2, 1.21, -0.17, 0.05, 0.38, 4, 1.36, 0.13, 0.57)


def bake():
    fields = render_atlases((SHOULDER, SLAP_CROWN), launch_surge, visible_surge_parcels,
                            FRAME_SECONDS, ATLAS_COVERAGE, VARIANT_COLUMNS)
    # Pack coverage into the positive response so both use the same warped lookup.
    positive = np.concatenate((fields["light_positive"], fields["density"]), axis=-1)
    output = ("flow", fields["flow"]), ("positive", positive), ("negative", fields["light_negative"])
    for channel, pixels in output:
        Image.fromarray(pixels).save(Path(__file__).with_name(f"launch_spray_{channel}.png"), compress_level=9)


if __name__ == "__main__":
    bake()
