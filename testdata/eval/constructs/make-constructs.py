#!/usr/bin/env python3
"""Writes the small PDFs that exercise the fixed-layout constructs a browser can't composite: knockout groups, overprint, a soft mask's
backdrop colour and transfer function, and the graphics state of a shading pattern. Run it in this folder; the output is deterministic.
"""
import hashlib


def stream(entries, data):
    return f"<< {entries} /Length {len(data)} >>\nstream\n{data}\nendstream"


def pdf(pages, extra=()):
    """pages: list of (content, resources); extra: bodies of the objects the resources name, numbered from 100."""
    bodies = {1: "<< /Type /Catalog /Pages 2 0 R >>", 3: "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"}
    kids = []
    for i, (content, res) in enumerate(pages):
        p = 10 + 2 * i
        kids.append(f"{p} 0 R")
        bodies[p] = f"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 240 200] /Resources << /Font << /F1 3 0 R >> {res} >> /Contents {p + 1} 0 R >>"
        bodies[p + 1] = stream("", content)
    bodies[2] = f"<< /Type /Pages /Kids [{' '.join(kids)}] /Count {len(kids)} >>"
    for i, b in enumerate(extra):
        bodies[100 + i] = b
    nums = sorted(bodies)
    out = "%PDF-1.7\n"
    offs = {}
    for n in nums:
        offs[n] = len(out.encode("latin-1"))
        out += f"{n} 0 obj\n{bodies[n]}\nendobj\n"
    x = len(out.encode("latin-1"))
    size = nums[-1] + 1
    out += f"xref\n0 {size}\n0000000000 65535 f \n"
    for n in range(1, size):
        out += f"{offs[n]:010d} 00000 n \n" if n in offs else "0000000000 65535 f \n"
    out += f"trailer\n<< /Size {size} /Root 1 0 R >>\nstartxref\n{x}\n%%EOF\n"
    return out.encode("latin-1")


def label(text):
    return f"0 g BT /F1 12 Tf 12 182 Td ({text}) Tj ET\n"


GROUP = "/Type /XObject /Subtype /Form /BBox [0 0 240 200]"
files = {}

# Knockout group: two overlapping half-transparent squares; knocked out, the second replaces the first where they overlap.
ko = stream(f"{GROUP} /Group << /S /Transparency /K true >> /Resources << /ExtGState << /G << /ca 0.5 >> >> >>",
            "/G gs 1 0 0 rg 30 30 100 100 re f 0 0 1 rg 80 60 100 100 re f")
files["knockout.pdf"] = pdf([(label("Knockout group") + "/F Do", "/XObject << /F 100 0 R >>")], [ko])

# Knockout group with a blend mode inside.
kb = stream(f"{GROUP} /Group << /S /Transparency /K true >> /Resources << /ExtGState << /M << /BM /Multiply >> >> >>",
            "/M gs 1 1 0 rg 30 30 100 100 re f 0 1 1 rg 80 60 100 100 re f")
files["knockout-blend.pdf"] = pdf([(label("Knockout, multiply") + "/F Do", "/XObject << /F 100 0 R >>")], [kb])

# Knockout group of opaque content: the same as an ordinary group, so it stays markup.
ko2 = stream(f"{GROUP} /Group << /S /Transparency /K true >> /Resources << >>",
             "1 0 0 rg 30 30 100 100 re f 0 0 1 rg 80 60 100 100 re f")
files["knockout-opaque.pdf"] = pdf([(label("Knockout, opaque") + "/F Do", "/XObject << /F 100 0 R >>")], [ko2])

# Overprint: two squares with overprint on (RGB, so colour conversion plays no part); the reference render does not simulate overprint.
files["overprint.pdf"] = pdf([(label("Overprint") + "0 0.62 0.89 rg 30 30 100 100 re f /G gs 0.9 0 0.49 rg 80 60 100 100 re f",
                               "/ExtGState << /G << /op true /OP true /OPM 1 >> >>")])

# Soft mask backdrop colour: the mask group covers part of the page; elsewhere the backdrop's luminosity applies.
mask = stream("/Type /XObject /Subtype /Form /BBox [50 50 190 150] /Group << /S /Transparency /CS /DeviceGray >>", "1 g 80 70 80 60 re f")
pages = []
for bc in ("/BC [1]", "/BC [0.5]"):
    pages.append((label("Soft mask " + bc) + "/G gs 0.8 0.1 0.1 rg 20 20 200 150 re f",
                  f"/ExtGState << /G << /SMask << /Type /Mask /S /Luminosity /G 100 0 R {bc} >> >> >>"))
files["softmask-bc.pdf"] = pdf(pages, [mask])

# Soft mask transfer function (inverts): where the mask paints nothing its value is 0, which becomes 1.
mask2 = stream("/Type /XObject /Subtype /Form /BBox [0 0 240 200] /Group << /S /Transparency /CS /DeviceGray >>", "0.75 g 80 70 80 60 re f")
files["softmask-tr.pdf"] = pdf([(label("Soft mask transfer") + "/G gs 0.1 0.4 0.8 rg 20 20 200 150 re f",
                                 "/ExtGState << /G << /SMask << /Type /Mask /S /Luminosity /G 100 0 R /TR << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >> >> >> >>")], [mask2])

# A shading pattern with its own graphics state (half transparent).
sp = "<< /PatternType 2 /ExtGState << /ca 0.5 >> /Shading << /ShadingType 2 /ColorSpace /DeviceRGB /Coords [20 0 220 0] /Extend [true true] /Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> >> >>"
files["pattern-extgstate.pdf"] = pdf([(label("Shading pattern state") + "0.9 g 20 20 200 150 re f /Pattern cs /P scn 40 40 160 110 re f", "/Pattern << /P 100 0 R >>")], [sp])

for name, data in files.items():
    open(name, "wb").write(data)
    print(f"constructs/{name},,generated test document (make-constructs.py),MIT OR Apache-2.0,{hashlib.sha256(data).hexdigest()},\"Recursive AI, LLC\"")
