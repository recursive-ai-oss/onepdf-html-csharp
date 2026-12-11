# Safety

PDF files are untrusted input, and HTML is executable in a browser, so the output is built to be inert:

- It never contains script and never refers to a remote resource. Nothing is fetched.
- Every piece of text and every attribute value goes through one serialiser (OneHtml's), which escapes it. No markup is built by concatenating document text.
- Only `http`, `https`, `mailto` and in-document link targets are kept. `javascript:`, `file:`, `data:` and the rest are dropped with a diagnostic, and PDF JavaScript and actions are never converted.
- Parsing and output are bounded: OnePDF's `PdfLimits` plus `MaxInputBytes`, `MaxOutputBytesPerPage`, `MaxAssetsPerPage` and `MaxRasterPixels`.
- The same input and options give byte-identical output at any degree of parallelism.

HTML to PDF runs no script either. A document reads files only below its input's folder, and reads the network only when the input is a URL or you turn it on, with `http`/`https` only, size, count, time and redirect limits, and loopback, link-local and private addresses refused unless you allow them.
