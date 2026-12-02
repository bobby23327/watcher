import argparse
import re
import shutil
from pathlib import Path


PROJECT_ROOT = Path(__file__).resolve().parents[2]
FIXTURES = Path(__file__).resolve().with_name("fixtures")
FIXTURE_FILES = ("project.godot", "canvas_probe.gd", "canvas_probe.tscn")
CAPTURE_SHADERS = (
    Path("world/weather/foam_transport.gdshader"),
    Path("world/weather/sea_sky_cache.gdshader"),
)
INCLUDE = re.compile(r'^\s*#include\s+"([^"]+)"', re.MULTILINE)
GLOBAL_UNIFORM = re.compile(r"\bglobal\s+uniform\b")
RESOURCE_PREFIX = "res://"


def capture_shader_sources() -> set[Path]:
    pending = list(CAPTURE_SHADERS)
    sources = set()
    while pending:
        relative = pending.pop()
        if relative in sources:
            continue
        path = PROJECT_ROOT / relative
        code = path.read_text(encoding="utf-8-sig")
        if GLOBAL_UNIFORM.search(code):
            raise ValueError(f"The Canvas fixture needs shader globals for {relative}.")
        sources.add(relative)
        for name in INCLUDE.findall(code):
            if name.startswith(RESOURCE_PREFIX):
                include = PROJECT_ROOT / name.removeprefix(RESOURCE_PREFIX)
            else:
                include = path.parent / name
            pending.append(include.resolve(strict=True).relative_to(PROJECT_ROOT))
    return sources


def prepare_fixture(output: Path) -> None:
    sources = capture_shader_sources()
    output.mkdir(parents=True)
    for name in FIXTURE_FILES:
        shutil.copyfile(FIXTURES / name, output / name)
    for relative in sorted(sources):
        target = output / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(PROJECT_ROOT / relative, target)
    print(f"Copied {len(sources)} production shader sources and includes to {output}.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Prepare the two HDR Canvas capture passes.")
    parser.add_argument("output", type=Path)
    prepare_fixture(parser.parse_args().output.resolve())
