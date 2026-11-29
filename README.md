# Hyperion Screen Capture (Windows Grabber)

<p>
<a href="https://github.com/sabaatworld/HyperionScreenCap/releases"><img src="https://img.shields.io/github/v/release/sabaatworld/HyperionScreenCap?include_prereleases"/></a>
<a href="https://github.com/sabaatworld/HyperionScreenCap/releases"><img src="https://img.shields.io/github/release-date/sabaatworld/HyperionScreenCap"/></a>
<a href="https://github.com/sabaatworld/HyperionScreenCap/releases"><img src="https://img.shields.io/github/downloads/sabaatworld/HyperionScreenCap/total?color=ffa500"/></a>
</p>

Windows screen capture program for the [Hyperion](https://github.com/tvdzwan/hyperion) open-source Ambilight project.

> **About this fork** — Maintained continuation of [sabaatworld/HyperionScreenCap](https://github.com/sabaatworld/HyperionScreenCap) (last release in 2022). Changes in 2.10:
> - Monitors are identified by their Windows device identity instead of adapter/monitor indices, so captures no longer swap after sleep, resolution changes or fullscreen switches.
> - The capture never gives up: it recovers automatically from sleep, lock screen, UAC prompts, exclusive fullscreen, resolution changes and Hyperion server restarts.
> - Optional pause when the monitors are turned off (with "Pause on system suspend").
> - Lower video memory use: the image is downscaled directly on the GPU, without a full resolution copy of the screen.
> - Lower CPU use and less garbage collection when converting the captured image.
> - Fixes with several Hyperion servers per capture (one frame captured once for all servers, second server now connected), flatbuffers priority registered again after a reconnection.

The program uses DirectX 9/11 to capture the screen, resize it and send it to the FlatBuffer or ProtoBuffer interface of Hyperion.

**Changelog and official forum thread:** https://hyperion-project.org/threads/1018

## Dependencies

**The following dependencies need to be installed manually**

[Microsoft DotNet 4.0](https://www.microsoft.com/en-us/download/details.aspx?id=17718)

[DirectX End-User Runtime](https://www.microsoft.com/en-us/download/details.aspx?displaylang=en&id=35)

**If screen capture is not working, install the following dependencies as well**

[Visual C++ Redistributable for Visual Studio 2012](https://www.microsoft.com/en-us/download/details.aspx?id=30679)

[Microsoft Visual C++ 2010 Service Pack 1](https://www.microsoft.com/en-us/download/details.aspx?id=26999)

[Microsoft Visual C++ 2008 Service Pack 1](https://www.microsoft.com/en-us/download/details.aspx?id=26368)

## Download

Simply download and install [SetupHyperionScreenCapture.exe](https://github.com/sabaatworld/HyperionScreenCap/releases) from the latest release.

## Configuration

The application can be configured using the setup window which can be accessed by right clicking on the system tray icon. The defaults for most of the settings should work out of the box.
Description of the configuration parameters can be found on the help tab of the setup window.

## Setup Window

### Manage screen capture configurations and other application level settings.

![Setup Window General Tab](Screenshots/1.png)


### Select between DirectX11 & DirectX9 capture methods and define one or more Hyperion server destinations.

![Setup Window Edit Capture Configuration](Screenshots/2.png)

### Use the help tab to understand how to configure screen captures.

![Setup Window Help Tab](Screenshots/3.png)

## DirectX11 4K @ 60Hz HDR Demo

[![Hyperion TV Ambient Light 4K 60Hz](https://img.youtube.com/vi/gY6-J97fXKc/0.jpg)](https://www.youtube.com/watch?v=gY6-J97fXKc "Hyperion TV Ambient Light 4K 60Hz")

## Credits

Icons made by [mynamepong](https://www.flaticon.com/authors/mynamepong), [Good Ware](https://www.flaticon.com/authors/good-ware), [Freepik](https://www.flaticon.com/authors/freepik)
and [Kiranshastry](https://www.flaticon.com/authors/kiranshastry) from [www.flaticon.com](https://www.flaticon.com/)
