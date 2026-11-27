"""Tileable relief for beeswaxed cloth, pebbled hide and brushed fittings (RGB)."""
from pathlib import Path
import numpy as np
from PIL import Image

SIZE = 512
rng = np.random.default_rng(1638)
y,x = np.mgrid[0:SIZE,0:SIZE]/SIZE


def mottling():
    value = np.zeros_like(x)
    for amp,frequency in ((.16,2),(.09,4),(.06,8),(.04,18),(.025,38)):
        for _ in range(4):
            a,b = rng.integers(-frequency,frequency+1,2)
            value += amp*.5*np.sin(2*np.pi*(a*x+b*y+rng.random()))
    return value


def hide():
    count = 31
    offset = rng.uniform(.08,.92,(count,count,2))
    gx,gy = (x*count).astype(int),(y*count).astype(int)
    distances = []
    for dy in (-1,0,1):
        for dx in (-1,0,1):
            seed = offset[(gy+dy)%count,(gx+dx)%count]
            distances.append(((gx+dx+seed[:,:,0]-x*count)*.83)**2+(gy+dy+seed[:,:,1]-y*count)**2)
    nearest = np.sqrt(np.partition(distances,1,axis=0)[:2])
    return .26+.42*np.tanh(6*(nearest[1]-nearest[0]))+.44*mottling()


def weave():
    warp = np.cos(2*np.pi*(x*64+.24*np.sin(2*np.pi*y*16)))
    weft = np.cos(2*np.pi*(y*64+.20*np.sin(2*np.pi*x*16)))
    over = .5+.5*np.cos(2*np.pi*(x*16-y*16))
    return .49+.18*(warp*over+weft*(1-over))+.52*mottling()


if __name__ == "__main__":
    metal = .51+mottling()+.052*np.cos(2*np.pi*(85*y+2*x))
    grain = np.stack((weave(),hide(),metal),axis=2)+rng.normal(0,.018,(SIZE,SIZE,1))
    Image.fromarray(np.uint8(255*np.clip(grain,0,1))).save(Path(__file__).resolve().parents[1]/"workwear_grain.png")
