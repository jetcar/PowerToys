# Mouse Without Borders standalone

This directory contains only Mouse Without Borders and the small managed compatibility layer it needs. It has no C++ projects and does not require Visual Studio or Visual Studio Build Tools.

Requirements:

- Windows 10 or 11 x64
- .NET 10 SDK

Build the application, helper, service, and MSI:

```powershell
.\build.ps1
```

The installer is written to `artifacts\installer` and copied to `C:\share` when that folder exists.
