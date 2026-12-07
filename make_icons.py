import os
from PIL import Image, ImageDraw

def create_badge_icon(filename_base, bg_color, fg_color, border_color=(0, 0, 0, 255)):
    # Render at 256x256 for smooth curves, then generate high-quality mipmaps
    size = 256
    im = Image.new('RGBA', (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(im)

    # 1. Outer rounded rectangle / badge with black border
    # Margins: 8px border
    margin = 8
    radius = 48
    border_width = 16

    # Draw outer black border
    draw.rounded_rectangle([margin, margin, size - margin, size - margin], radius=radius, fill=border_color)
    # Draw inner vibrant background
    inner_margin = margin + border_width
    inner_radius = max(8, radius - border_width)
    draw.rounded_rectangle([inner_margin, inner_margin, size - inner_margin, size - inner_margin], radius=inner_radius, fill=bg_color)

    # 2. Draw Speaker Body
    # Center is (128, 128)
    # Speaker box: left=56, top=96, right=96, bottom=160
    # Speaker cone: polygon [(96, 96), (144, 60), (144, 196), (96, 160)]
    speaker_pts = [
        (60, 96),
        (96, 96),
        (148, 56),
        (148, 200),
        (96, 160),
        (60, 160)
    ]
    draw.polygon(speaker_pts, fill=fg_color)

    # 3. Sound waves (arcs)
    # Small wave
    draw.arc([130, 96, 180, 160], start=-55, end=55, fill=fg_color, width=16)
    # Medium wave
    draw.arc([145, 72, 215, 184], start=-55, end=55, fill=fg_color, width=16)

    # Save PNG
    im.save(f"{filename_base}.png", format="PNG")

    # Generate multi-res ICO with true 32-bit RGBA (no 16-color palette loss!)
    sizes = [(16, 16), (20, 20), (24, 24), (32, 32), (48, 48), (64, 64)]
    im.save(f"{filename_base}.ico", format="ICO", sizes=sizes)
    print(f"Generated {filename_base}.ico with sizes {sizes}")

if __name__ == "__main__":
    # AUTO ON: Luminous Neon Emerald (#00E659) badge with black border and deep black speaker
    create_badge_icon("speaker_auto", bg_color=(0, 230, 89, 255), fg_color=(0, 0, 0, 255), border_color=(0, 0, 0, 255))

    # MANUAL / OFF: Deep Navy Slate badge with crisp white speaker
    create_badge_icon("speaker", bg_color=(15, 45, 90, 255), fg_color=(255, 255, 255, 255), border_color=(0, 0, 0, 255))

    # ERROR / ALERT: Vibrant Crimson badge with crisp white speaker
    create_badge_icon("speaker_error", bg_color=(235, 45, 35, 255), fg_color=(255, 255, 255, 255), border_color=(0, 0, 0, 255))
