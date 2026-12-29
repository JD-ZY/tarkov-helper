# Third-party notices

## RatEye (grid detection algorithm + cell border asset)

`ItemGridDetector.cs` and `ItemIconMatcher.cs` in this project port grid-line
detection and icon template-matching logic from RatEye
(https://github.com/RatScanner/RatEye), and `assets/cell_full_border.png` is
copied directly from that project's Resources folder.

RatEye's licence is based on the Elastic License 2.0 (ELv2). A full copy is in
`RatEye-LICENSE.txt` next to this file, taken from
https://github.com/RatScanner/RatEye/blob/master/LICENSE

The code has been modified: it was ported to this project and adapted to its
own screen capture and matching. This file is the notice of that required by
the licence, and must be kept with every copy of the app.

## Libraries

These come with the app unchanged, as separate files next to the program.
The full licences named here are in the `licences` folder.

| Library | Licence | Copyright | Where it's from |
| --- | --- | --- | --- |
| ScreenCapture.NET, HPPH | LGPL-2.1 | © Darth Affe 2024 | https://github.com/DarthAffe/ScreenCapture.NET, https://github.com/DarthAffe/HPPH |
| Tesseract and its English data | Apache-2.0 | 2012-2020 Charles Weld; Google and the Tesseract authors | https://github.com/charlesw/tesseract, https://github.com/tesseract-ocr/tessdata |
| OpenCvSharp and OpenCV | Apache-2.0 | 2008-2026 shimat; the OpenCV team | https://github.com/shimat/opencvsharp, https://github.com/opencv/opencv |
| Svg.Custom | MS-PL | © Wiesław Šoltés 2026; the SVG.NET authors | https://github.com/wieslawsoltes/Svg.Skia |
| Svg.Skia, ShimSkiaSharp, Svg.Model | MIT | © Wiesław Šoltés 2026 | https://github.com/wieslawsoltes/Svg.Skia |
| SkiaSharp, HarfBuzzSharp | MIT | © Microsoft Corporation and Xamarin | https://github.com/mono/SkiaSharp |
| ExCSS | MIT | Tyler Brinks | https://github.com/TylerBrinks/ExCSS |
| OpenTK, GLWpfControl | MIT | © 2020 Team OpenTK | https://github.com/opentk |
| SharpGen.Runtime | MIT | © 2010-2017 Alexandre Mutel, 2017-2023 Jeremy Koritzinsky | https://github.com/SharpGenTools/SharpGenTools |
| Vortice | MIT | © Amer Koleci and contributors | https://github.com/amerkoleci/Vortice.Windows |
| .NET | MIT | © .NET Foundation and contributors | https://github.com/dotnet |

The MIT licence, for each library above that uses it:

> Permission is hereby granted, free of charge, to any person obtaining a copy
> of this software and associated documentation files (the "Software"), to deal
> in the Software without restriction, including without limitation the rights
> to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
> copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in
> all copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
> IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
> FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
> AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
> LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
> OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
> SOFTWARE.

## Data and pictures

Quests, items, prices, maps and item pictures come from https://tarkov.dev, a
community project. The maps are downloaded from there when they're opened, and
their authors are named on the map. Escape from Tarkov and everything in it
belong to Battlestate Games, who haven't made or approved this app.
