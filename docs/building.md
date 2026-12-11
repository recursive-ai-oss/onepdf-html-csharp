# Building and testing

```
dotnet build OnePdf.Html.slnx
dotnet test --solution OnePdf.Html.slnx
dotnet publish tests/OnePdf.Html.AotSmoke -r linux-x64   # NativeAOT check; use your own RID
dotnet publish tests/OnePdf.Html.Render.AotSmoke -r linux-x64
```

Set `ONEPDF_HTML_ARTIFACTS` to move build output out of the checkout. Every code sample in the README and the guides is compiled and run by `tests/OnePdf.Html.Docs.Tests`.
