from __future__ import annotations

import math
import shutil
import struct
import subprocess
import sys
from io import BytesIO
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


def get_font(size: int) -> ImageFont.ImageFont:
    for name in ("segoeui.ttf", "arial.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default()


def create_animated_gif(path: Path) -> None:
    width, height = 640, 360
    frames: list[Image.Image] = []
    font = get_font(34)
    small = get_font(22)

    for index in range(96):
        progress = index / 95
        image = Image.new("RGB", (width, height), "#14213d")
        draw = ImageDraw.Draw(image)

        x = 70 + int((width - 190) * progress)
        y = height // 2 + int(math.sin(progress * math.tau * 2) * 70)
        draw.rounded_rectangle((28, 28, width - 28, height - 28), radius=24, outline="#8ecae6", width=4)
        draw.ellipse((x - 42, y - 42, x + 42, y + 42), fill="#ffb703", outline="#fb8500", width=5)
        draw.text((52, 54), "QuickLook-Next GIF race test", fill="#ffffff", font=font)
        draw.text((52, height - 72), f"Frame {index + 1:03d} / 96", fill="#caf0f8", font=small)
        frames.append(image)

    durations = [35, 35, 70, 35] * 24
    frames[0].save(
        path,
        format="GIF",
        save_all=True,
        append_images=frames[1:],
        duration=durations[: len(frames)],
        loop=0,
        optimize=False,
    )


def create_animated_apng(path: Path) -> None:
    width, height = 640, 360
    frames: list[Image.Image] = []
    font = get_font(32)
    small = get_font(21)

    for index in range(32):
        progress = index / 31
        image = Image.new("RGBA", (width, height), (20, 33, 61, 255))
        draw = ImageDraw.Draw(image)

        x = 75 + int((width - 200) * progress)
        y = height // 2 + int(math.sin(progress * math.tau) * 72)
        draw.rounded_rectangle(
            (28, 28, width - 28, height - 28),
            radius=24,
            outline=(142, 202, 230, 255),
            width=4,
        )
        draw.ellipse(
            (x - 44, y - 44, x + 44, y + 44),
            fill=(255, 183, 3, 255),
            outline=(251, 133, 0, 255),
            width=5,
        )
        draw.text((52, 54), "QuickLook-Next APNG test", fill=(255, 255, 255, 255), font=font)
        draw.text(
            (52, height - 72),
            f"Frame {index + 1:02d} / 32",
            fill=(202, 240, 248, 255),
            font=small,
        )
        frames.append(image)

    frames[0].save(
        path,
        format="PNG",
        save_all=True,
        append_images=frames[1:],
        duration=[40, 40, 80, 40] * 8,
        loop=0,
        disposal=1,
        blend=0,
    )


def create_malformed_apng(path: Path, animated_apng: Path) -> None:
    data = animated_apng.read_bytes()
    animation_control = data.find(b"acTL")
    if animation_control < 4:
        raise RuntimeError("Pillow did not create an acTL chunk for the APNG test")

    # Keep through the complete acTL chunk, then leave a truncated fcTL header.
    chunk_end = animation_control - 4 + 4 + 4 + 8 + 4
    path.write_bytes(data[:chunk_end] + b"\x00\x00\x00\x1a" + b"fcTL")


def run_ffmpeg(*arguments: str) -> None:
    ffmpeg = shutil.which("ffmpeg")
    if not ffmpeg:
        raise RuntimeError("FFmpeg is required to generate the WebP test files")

    result = subprocess.run(
        [ffmpeg, "-hide_banner", "-loglevel", "error", "-y", *arguments],
        check=False,
    )
    if result.returncode != 0:
        raise RuntimeError(f"FFmpeg failed with exit code {result.returncode}")


def create_animated_webp(path: Path) -> None:
    run_ffmpeg(
        "-f", "lavfi",
        "-i", "testsrc2=size=560x315:rate=25",
        "-t", "2",
        "-c:v", "libwebp_anim",
        "-lossless", "0",
        "-q:v", "78",
        "-loop", "0",
        str(path),
    )


def create_static_webp(path: Path) -> None:
    run_ffmpeg(
        "-f", "lavfi",
        "-i", "testsrc2=size=480x270:rate=1",
        "-frames:v", "1",
        "-c:v", "libwebp",
        "-lossless", "0",
        "-q:v", "85",
        str(path),
    )


def create_malformed_webp(path: Path, animated_webp: Path) -> None:
    data = animated_webp.read_bytes()
    if not data.startswith(b"RIFF") or data[8:12] != b"WEBP":
        raise RuntimeError("Pillow did not create a RIFF WebP test file")
    path.write_bytes(data[:44])


def create_static_png(path: Path) -> None:
    image = Image.new("RGBA", (480, 270), (20, 33, 61, 255))
    draw = ImageDraw.Draw(image)
    draw.rounded_rectangle(
        (24, 24, 456, 246),
        radius=22,
        outline=(142, 202, 230, 255),
        width=5,
    )
    draw.text(
        (54, 112),
        "Static PNG fallback",
        fill=(255, 255, 255, 255),
        font=get_font(32),
    )
    image.save(path, format="PNG")


def create_malformed_static_images(image_dir: Path) -> None:
    image = Image.new("RGB", (480, 270), (33, 57, 87))
    draw = ImageDraw.Draw(image)
    draw.text(
        (54, 112),
        "Truncated static image",
        fill=(255, 255, 255),
        font=get_font(32),
    )

    jpeg = BytesIO()
    image.save(jpeg, format="JPEG", quality=88)
    # Remove the end-of-image marker without touching the valid file header.
    (image_dir / "malformed-jpeg.jpg").write_bytes(jpeg.getvalue()[:-2])

    png = BytesIO()
    image.save(png, format="PNG")
    # Pillow writes IEND as the final 12-byte chunk.
    (image_dir / "malformed-png.png").write_bytes(png.getvalue()[:-12])

    bmp = BytesIO()
    image.save(bmp, format="BMP")
    # The BMP header still advertises the complete size, but pixel rows are missing.
    (image_dir / "malformed-bmp.bmp").write_bytes(bmp.getvalue()[:-32])

    image.save(image_dir / "static-image.tiff", format="TIFF")

    # One IFD entry is announced, but the entry table and next-IFD pointer are absent.
    malformed_tiff = (
        b"II"
        + struct.pack("<H", 42)
        + struct.pack("<I", 8)
        + struct.pack("<H", 1)
        + b"\x00" * 4
    )
    (image_dir / "malformed-tiff.tiff").write_bytes(malformed_tiff)

    # The first ISO-BMFF box declares 100 bytes, while the file ends after the box header.
    malformed_avif = (
        struct.pack(">I", 100)
        + b"ftyp"
        + b"avif"
        + b"\x00" * 4
        + b"avif"
    )
    (image_dir / "malformed-avif.avif").write_bytes(malformed_avif)

    (image_dir / "empty-image.png").write_bytes(b"")
    (image_dir / "wrong-type.jpg").write_bytes(png.getvalue())


def create_cursor(path: Path) -> None:
    size = 32
    image = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)
    draw.polygon(
        [(5, 3), (5, 27), (12, 21), (17, 30), (22, 28), (17, 19), (26, 19)],
        fill=(250, 219, 45, 255),
        outline=(25, 25, 25, 255),
        width=2,
    )

    pixels = image.load()
    xor = bytearray()
    for y in range(size - 1, -1, -1):
        for x in range(size):
            red, green, blue, alpha = pixels[x, y]
            xor.extend((blue, green, red, alpha))

    mask_stride = ((size + 31) // 32) * 4
    and_mask = bytearray(mask_stride * size)
    bitmap_info = struct.pack(
        "<IiiHHIIiiII",
        40,
        size,
        size * 2,
        1,
        32,
        0,
        len(xor) + len(and_mask),
        0,
        0,
        0,
        0,
    )
    resource = bitmap_info + bytes(xor) + bytes(and_mask)

    icon_dir = struct.pack("<HHH", 0, 2, 1)
    entry = struct.pack(
        "<BBBBHHII",
        size,
        size,
        0,
        0,
        5,
        5,
        len(resource),
        6 + 16,
    )
    path.write_bytes(icon_dir + entry + resource)


def main() -> None:
    if len(sys.argv) != 2:
        raise SystemExit("usage: qkn_test_media.py <test-root>")

    root = Path(sys.argv[1])
    image_dir = root / "Images"
    cursor_dir = root / "Cursor"
    image_dir.mkdir(parents=True, exist_ok=True)
    cursor_dir.mkdir(parents=True, exist_ok=True)

    animated_apng = image_dir / "animated-apng-test.png"
    create_animated_gif(image_dir / "animated-race-test.gif")
    create_animated_apng(animated_apng)
    create_malformed_apng(image_dir / "malformed-apng.png", animated_apng)
    animated_webp = image_dir / "animated-webp-test.webp"
    create_animated_webp(animated_webp)
    create_static_webp(image_dir / "static-image.webp")
    create_malformed_webp(image_dir / "malformed-webp.webp", animated_webp)
    create_static_png(image_dir / "static-image.png")
    create_malformed_static_images(image_dir)
    create_cursor(cursor_dir / "generated-cursor.cur")


if __name__ == "__main__":
    main()
