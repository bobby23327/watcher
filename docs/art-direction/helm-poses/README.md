# 驾驶位姿势参考

这三张 ImageGen 参考图用于给守望员摆驾驶姿势。按驾驶座和实体控件的实际尺寸确定握点与落脚点。

| 参考图 | 建模和动作取舍 |
| --- | --- |
| [握住油门](helm-grip.webp) | 拇指朝上，手掌从握把外侧包住橡胶。握柄顶部露出食指，肘部靠近身体。 |
| [松手、移手、悬停](helm-transfer.webp) | 手指先松开，手掌向外让开杆头，再沿弧线抬起。胸口略向前倾，双脚踩在舱底。 |
| [食指点按](helm-press.webp) | 从按键右缘伸出食指，留出图标。手背延续前臂方向，悬停时食指微屈，按下时指垫向前伸。 |

两只手套的食指与拇指都有较宽的指腹，背面保留圆弧。指腹和指尖共用同一张蒙皮网格。[手套模型源](../../../game/keeper/authoring/keeper_glove.py) · [驾驶与工位实机动图](../../media/keeper-device-grips.webp)

<details>
<summary>查看三张图的原始 ImageGen 提示词</summary>

**握住油门**

```text
Use case: stylized-concept. Create an original landscape game animation modeling reference, a single clean close side-three-quarter view of a keeper seated at the helm of a small working survey launch. Focus the middle of the frame on the RIGHT gloved hand physically holding the near-vertical narrow black rubber throttle at the side of the seat; the thumb and first finger are highest, the thumb opposes the fingers, fingertip pads curl around the far side, knuckles descend progressively, there is some black knob visible above the index. Wrist follows forearm toward bow with a relaxed handshake roll, elbow hangs by right rib, down and aft. Frame from lower ribs to fingertips; show adjacent left hand planted on lower-left wooden wheel and a little black column of three dim mint-green button icons forward and above the throttle for spatial context. Character wears a faded olive/seaweed-green waxed oilskin sleeve with navy knit cuff and soft dark-brown work glove. Weathered teal boat, dull steel, subdued sea daylight, broad hand-painted brush planes of digital gouache and restrained low-poly game geometry; practical maritime shapes matching an indie painterly 3D game. Anatomically convincing, playable simple silhouette, exactly five digits per hand, natural proportions. No arrows, writing, labels, sparkles, extra figures, collage or UI. Model sheet level of legibility, sufficient soft fill on the brown gloves.
```

**离杆与悬停**

```text
Use case: stylized-concept. Original wide animation reference sheet in a painterly maritime Godot-style game's visual language. Three equal consecutive separate panels without captions; within each, same camera three-quarter profile over a seated operator's right side, same scale, aligned side of seat, same dark vertical rubber throttle at lower right hip, same short stack of 3 mint pictogram buttons higher and farther toward bow on left of each composition. Exactly one right arm and right hand visible in each frame. Show a natural transition: in first the gloved fingers have just opened in a loose C around the upright stick, neutral wrist and the elbow low; in second the hand clears the knob, travelling forward and lifting on a shallow arc, fingers relaxed with index leading, wrist follows forearm; in third index gently extends toward a panel button, other fingers retain a staggered half curl, elbow still down, palm just outside the panel. Side view: bow and controls at image left, body to right. Olive drab waxed sleeve, navy cuff, warm dark leather glove, brushed teal marine enamel, fir deck. Restrained broad gouache brush textures, subtly faceted in-game forms, natural proportions with no exaggerated foreshortening. Legible study for posing an actual 3D rig. Plain backgrounds, no text, arrows, action lines, markers, UI, borders, other arms or people.
```

**食指点按**

```text
Use case: stylized-concept. Generate an original landscape first-person cockpit key-pose reference for a stylized painted 3D game of a coastal keeper. Tight frame on the starboard edge of a little working launch's binnacle: three small physical rectangular black keys on a vertical strip with simple faint mint line glyphs headlamp, water sounding, compass. A RIGHT hand approaches from the lower right, knuckles viewed from their back in three-quarter view; the PAD of the slightly flexed index finger gently touches the exposed outer right edge of the middle button, leaving its center glyph and the other two keys readable. Other three fingers are visibly separate and folded with subtly different degrees of flexion; thumb rests against side of middle finger, wrist nearly aligned with forearm, relaxed elbow below the field. A little of a narrow UPRIGHT rubber throttle knob is visible below, conspicuously behind the panel toward pilot. Soft brown leather glove, dark ribbed cuff, dull olive green waxed oilskin. Blue-green sea light and amber bounce reveal a sculpted glove with broad knuckle planes and simple seams, not glossy; worn teal enamel, weathered plank coaming. Real anatomical proportions and clear playable silhouette, brushy gouache-painted low-poly material style. No text, arrows, overlaid UI, faces, other people or repeated hands.
```

</details>
