# Test data

PDF files the tests convert. `MANIFEST.csv` lists every file with its source, license and SHA-256.

| Folder | What | License |
|---|---|---|
| `realworld/` | Real-world PDFs, unmodified: US federal works and CC BY 4.0 documents | per file, in `MANIFEST.csv` |
| `pdf20examples/` | The PDF Association's PDF 2.0 examples, unmodified (`LICENSE.md` alongside) | CC BY-SA 4.0 |
| `govdocs/` | A selection of US federal documents from GovDocs1, unmodified | US government works |
| `generated/` | Files made for tests (Chrome, LibreOffice, TeX and hand-assembled), including encrypted ones; `truth/` holds the passwords of the encrypted files | MIT OR Apache-2.0 |
| `repros/` | Small files that reproduced bugs in the PDF library | MIT OR Apache-2.0 |
| `smoke/` | The file the NativeAOT smoke app converts | MIT OR Apache-2.0 |

No test data goes into any NuGet package.
