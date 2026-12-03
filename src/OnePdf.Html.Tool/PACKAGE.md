# RecursiveAI.OnePdf.Html.Tool

The `onepdf-html` command-line tool: PDF to HTML (reflowing or fixed-layout) and HTML to PDF.

```
dotnet tool install -g RecursiveAI.OnePdf.Html.Tool

onepdf-html report.pdf                               # report.html beside the input
onepdf-html report.pdf --mode fixed -o fixed.html
onepdf-html report.pdf --per-page --assets files --pages 1-5
onepdf-html page.html                                # page.pdf beside the input
onepdf-html https://example.org/ -o page.pdf --page-size A4 --page-numbers --profile ua1
onepdf-html a.html b.html -o out/
```

The direction follows the input: a PDF becomes HTML; an HTML file, a URL or standard input becomes a PDF. The tool installs as a native executable on linux-x64, linux-arm64, osx-arm64 and win-x64 (no .NET runtime start, so a short document converts in tens of milliseconds) and as a framework-dependent package on every other platform; the output is byte-identical either way.

Exit codes: 0 done, 1 failed, 2 usage, 3 password needed, 130 cancelled. Diagnostics and the summary go to standard error, so `-o -` can be piped.

- Every option: https://github.com/recursive-ai-oss/onepdf-html-csharp/blob/main/docs/cli.md
- Source and documentation: https://github.com/recursive-ai-oss/onepdf-html-csharp
- Licensed under MIT or Apache-2.0. Third-party notices are in `THIRD-PARTY-NOTICES.md` in this package.
