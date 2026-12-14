# Third-party notices

`TrayEngine.cs` follows the system-tray capture approach of [systray-util](https://github.com/glzr-io/zebar/tree/main/crates/systray-util), distributed under the MIT License.

MIT License

Copyright (c) Glzr Software Pte. Ltd.

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.


## Liquid Glass frontend

The Liquid Glass UI in `ui/` uses the following open-source components:

- **Liquid Glass UI** — [liquidglass.onemorethink.dev](https://liquidglass.onemorethink.dev), [bilalgursen/liquid-glass](https://github.com/bilalgursen/liquid-glass). MIT License.
- **React** and **React DOM** — Copyright (c) Meta Platforms, Inc. and affiliates. MIT License. [react.dev](https://react.dev)
- **UI SDK** (`@ui-sdk/core`, `@ui-sdk/react`) — Apache-2.0 License. [ui-sdk.dev](https://ui-sdk.dev)
- **Lucide** (`lucide-react`) — ISC / MIT License. [lucide.dev](https://lucide.dev)
- **Tailwind CSS** — Copyright (c) Tailwind Labs, Inc. MIT License. [tailwindcss.com](https://tailwindcss.com)


## Windows runtime distribution

Both packages distribute components of the Windows App SDK (WinUI, Foundation, Base, and InteractiveExperiences) and WebView2 support files pulled in by WinUI. The portable package also distributes the Microsoft .NET Desktop Runtime. The corresponding license and notice files are included in the `licenses/` directory of each package.
