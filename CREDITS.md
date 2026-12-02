# Asset credits

All third-party art in this repository is **CC0 (public domain)** from [Poly Haven](https://polyhaven.com).
Attribution is not required; it is listed here so the sources are clear.

## Textures (1K, packed by `Tools/art/pack_textures.py` into `Assets/Resonance/Resources/Textures`)

| Game name | Poly Haven asset | Used for |
|---|---|---|
| `rock` | [Rock Boulder Dry](https://polyhaven.com/a/rock_boulder_dry) | basalt columns, rubble, liftable rocks, creatures |
| `cliff` | [Rock Face 03](https://polyhaven.com/a/rock_face_03) | tunnel walls, chamber formations, stone doors |
| `concrete` | [Concrete Layers 02](https://polyhaven.com/a/concrete_layers_02) | research station walls, columns, pedestals |
| `floor` | [Concrete Floor Worn 001](https://polyhaven.com/a/concrete_floor_worn_001) | floors and platforms |

## Scanned rock models (reduced by `Tools/art/decimate_rocks.py` into `Assets/Resonance/Resources/Meshes/rocks.bytes`)

| Poly Haven asset |
|---|
| [Rock 09](https://polyhaven.com/a/rock_09) |
| [Moon Rock 01](https://polyhaven.com/a/moon_rock_01) |
| [Moon Rock 03](https://polyhaven.com/a/moon_rock_03) |
| [Namaqualand Boulder 03](https://polyhaven.com/a/namaqualand_boulder_03) |

Only the geometry of the scans is used (reduced to about 1,600 and 420 triangles). Surfaces are shaded with the
tileable textures above through the `Resonance/Stone` triplanar shader.

## Rebuilding

```
python -I Tools/art/pack_textures.py <download>/textures Assets/Resonance/Resources/Textures
blender -b --factory-startup --python Tools/art/decimate_rocks.py -- <download>/models Assets/Resonance/Resources/Meshes/rocks.bytes
```

`<download>` holds one folder per Poly Haven asset id: `Diffuse`, `nor_gl` and `arm` maps at 1K for the textures, and
the 1K glTF for the models.
