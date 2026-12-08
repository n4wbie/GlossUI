# Gloss UI

Floating Liquid Glass padlock overlay for Caps Lock / Num Lock / Scroll Lock.
Pure .NET 8 WPF, zero NuGet packages, WH_KEYBOARD_LL hook, tray icon via Shell_NotifyIcon.

## Build GlossUI.exe (Windows, .NET 8 SDK) - run inside this folder

Self-contained single file (no runtime needed on the target PC):

    dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true

Small framework-dependent build (needs the .NET 8 Desktop Runtime):

    dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true

Output: bin\Release\net8.0-windows\win-x64\publish\GlossUI.exe   (use -r win-arm64 on ARM)

## Notes
- Live backdrop: while the overlay is visible, the screen region behind the card is grabbed ~30x/s (LiveFrameMs in
  OverlayWindow.xaml.cs) and blurred by WPF's BlurEffect. When hidden, the timer is stopped and every GDI/bitmap
  resource is released - zero CPU/GPU/memory use.
- The overlay excludes itself from capture (WDA_EXCLUDEFROMCAPTURE, Windows 10 2004+). On older builds it falls back
  to one snapshot per show.
- config.json lives next to the .exe (falls back to %AppData%\GlossUI). Delete it to restore the defaults.
- Overlay Glass Theme (Auto/Light/Dark) and Settings UI theme (Dark/Light/System) are independent settings.
- Icon: Assets\gloss.ico (16-256 px, used for the exe, tray and Settings window), Assets\gloss.png (header logo).
