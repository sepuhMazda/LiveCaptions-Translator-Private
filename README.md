<div align="center">

<img src="src/LiveCaptions-Translator.ico" width="128" height="128" alt="LiveCaptions-Translator Icon"/>

# LiveCaptions Translator `v0.5.1 Beta`

### *Real-time audio/speech translation tool based on Windows LiveCaptions*

[![Version](https://img.shields.io/badge/version-0.5.1%20Beta-0F766E)](https://github.com/sepuhMazda/LiveCaptions-Translator-Private/releases)
[![Windows 11](https://img.shields.io/badge/platform-Windows11-blue?logo=windows11&color=1E9BFA)](https://www.microsoft.com/en-us/software-download/windows11)
[![License](https://img.shields.io/badge/license-Apache--2.0-green)](LICENSE)

**English** | [中文](README_zh-CN.md)

</div>

> **Modified Edition (`v0.5.1 Beta`)** — Maintained by [@sepuhMazda](https://github.com/sepuhMazda), based on the upstream open-source project [SakiRinn/LiveCaptions-Translator](https://github.com/SakiRinn/LiveCaptions-Translator) (Apache-2.0).
>
> **Key Enhancements in This Edition:**
> - **Stay-Active Conversation UI**: Keeps translations visible during silence with 3 flexible views (*Feed*, *Split*, *Compact*) and free window resizing.
> - **Dedicated TV Presentation Mode (75"+)**: Multi-monitor 4K DPI-aware clean audience view (`32pt`–`140pt`, 3 High-Contrast themes, dual/single-screen).
> - **Dual-Persona Settings & PIN Lock**: Clean Simple Mode for daily operators + optional 4-digit PIN-locked Power User Mode.
> - **In-App LiveCaptions Spoken Language Switcher**: Change Windows LiveCaptions speech language directly inside Settings without leaving the app.
> - **Light / Dark Mode + Dynamic Windows Accent**: Instant theme toggle with optional Studio Teal or Windows system accent synchronization.
> - **4-Language UI & `id-ID` Support**: Full UI localization (`en-US`, `id-ID`, `zh-CN`, `zh-TW`), Indonesian translation across all APIs, dynamic SQLite folder switching, and `CSV`/`TXT`/`SRT` export.

## Overview

**✨ LiveCaptions Translator = Windows LiveCaptions + Translate API ✨**

This is a lightweight tool that seamlessly integrates translation APIs with Windows Live Captions, enabling real-time speech translation without requiring a Copilot+ PC.

Windows' built-in LiveCaptions is easy to use, uses few resources, and has extremely high recognition accuracy. If empowering it with the awesome translation capabilities of LLMs, you will get... possibly the best real-time translator available to date!

**🚀 Quick Start:** Download from [Releases](https://github.com/sepuhMazda/LiveCaptions-Translator-Private/releases) or build from source (`dotnet publish -c Release -r win-x64`).

<div align="center">
  <img src="images/preview.png" alt="Preview of LiveCaptions Translator" width="90%" />
  <br>
  <em style="font-size:80%">Preview of LiveCaptions Translator</em>
  <br>
</div>

## Features

- **🔄 Seamless Integration**

  Automatically invokes Windows LiveCaptions without opening separate windows. Provides a unified experience for real-time audio/speech translation.

  After your first use, Windows LiveCaptions will be hidden by default. You can show it again in the settings.

  <div align="center">
    <img src="images/show_livecaptions.png" alt="LiveCaptions Show/Hide button" width="90%" />
    <br>
    <em style="font-size:80%">LiveCaptions Show/Hide button</em>
    <br>
  </div>

  By enabling the ***Include microphone audio*** option in the setting of Windows LiveCaptions, you can achieve real-time speech translation!
  > ⚠️ **IMPORTANT:** You must change the source language in Windows LiveCaptions!

- **🎨 Modern Interface**

  Easy-to-use and clean Fluent UI aligned with modern Windows aesthetics.

  It can automatically switches between light and dark themes 🌓 based on the system setting.

- **🌐 Multiple Translation Services**

  Supports various translation engines, including 2 out-of-the-box Google Translate.

  Implemented translation engines are shown in the table below:

  <div align="center">

  | API                                                 | Type        | Hosting     |
  |-----------------------------------------------------|-------------|-------------|
  | [Ollama](https://ollama.com)                        | LLM-based   | Self-hosted |
  | OpenAI Compatible API                               | LLM-based   | Online      |
  | [OpenRouter](https://openrouter.ai)                 | LLM-based   | Online      |
  | Google Translate                                    | Traditional | Online      |
  | DeepL                                               | Traditional | Online      |
  | Youdao                                              | Traditional | Online      |
  | Baidu Translate                                     | Traditional | Online      |
  | [MTranServer](https://github.com/xxnuo/MTranServer) | Traditional | Self-hosted |
  | [LibreTranslate](https://libretranslate.com/)       | Traditional | Self-hosted |

  </div>

  It's strongly recommended using **LLM-based** translation engines, as LLMs excel at handling incomplete sentences and are adept at understanding context.

- **🪟 Overlay Window**

  Open a borderless, transparent overlay window to display subtitles, providing the most immersive experience. This is very useful for scenarios like gaming, videos, and live streams!

  You can even make it completely embedded into the screen, becoming part of it. This means it won't affect any of your operations at all! This is perfect for gamers.

  <div align="center">
    <img src="images/overlay_window.png" alt="Overlay Window" width="80%" />
    <br>
    <em style="font-size:80%">Overlay window</em>
    <br>
  </div>

  You can open the Overlay Window on the taskbar and adjust its parameters such as the window background and subtitle color, font size, and transparency. Extremely high configurability allows it to completely match your preferences!

  You can adjust the number of sentences displayed simultaneously in the *Overlay Sentences* section of the setting page.

- **⚙️ Flexible Controls**

  Supports Always-on-top window and convenient translation pause/resume, and you can copy text with a single click for quick share or saving.

- **📒 History Management**

  Records original and translated text, perfect for meetings, lectures, and important discussions.

  You can export all records as a CSV file.

  <div align="center">
    <img src="images/history.png" alt="Translation history" width="90%" />
    <br>
    <em style="font-size:80%">Translation history</em>
    <br>
  </div>

- **🎞️ Log Cards**

  Recent transcription records can be displayed as Log Cards, which helps you better grasp the context.

  You can enable it on the taskbar of the main page and change the number of cards in the *Log Cards* section of the setting page.

  <div align="center">
    <img src="images/log_cards.png" alt="Log cards" width="90%" />
    <br>
    <em style="font-size:80%">Log Cards</em>
    <br>
  </div>


## Prerequisites

<div align="center">

| Requirement                                                                                                           | Details                                     |
|-----------------------------------------------------------------------------------------------------------------------|---------------------------------------------|
| <img src="https://img.shields.io/badge/Windows-11%20(22H2+)-0078D6?style=for-the-badge&logo=windows&logoColor=white"> | With LiveCaptions support.                  |
| <img src="https://img.shields.io/badge/.NET-8.0+-512BD4?style=for-the-badge&logo=dotnet&logoColor=white">             | Recommended. Not test in previous versions. |

</div>

This tool is based on Windows LiveCaptions, which is available since **Windows 11 22H2**.

We suggest you have **.NET runtime 8.0** or higher installed. If you are not available to install one, you can download the ***with runtime*** version but its size is bigger.

<div align="center">
  <p align="center">
    <a href="https://github.com/SakiRinn/LiveCaptions-Translator/wiki">
      <img src="https://img.shields.io/badge/📚_Check_our_Wiki_for_detailed_information-2ea44f?style=for-the-badge" alt="Check our Wiki">
    </a>
  </p>
</div>

## Getting Started

> ⚠️ **IMPORTANT:** You must complete the following steps before running LiveCaptions Translator for the first time.
>
> For detailed information, see Microsoft's guide on [Using live captions](https://support.microsoft.com/en-us/windows/use-live-captions-to-better-understand-audio-b52da59c-14b8-4031-aeeb-f6a47e6055df).

### Step 1: Verify Windows LiveCaptions Availability

Confirm LiveCaptions is available on your system using any of these methods:

- Toggle **Live captions** in the quick settings
- Press **Win + Ctrl + L**
- Access via **Quick settings** > **Accessibility** > **Live captions**
- Open **Start** > **All apps** > **Accessibility** > **Live captions**
- Navigate to **Settings** > **Accessibility** > **Captions** and enable **Live captions**

### Step 2: Configure LiveCaptions

When you first start, Windows LiveCaptions will ask for your consent to process voice data on your device and prompt you to download language files to be used by on-device speech recognition.

After launching Windows LiveCaptions, click the **⚙️ gear** icon to open the setting menu, then select **Position** > **Overlaid on screen**.

> ⚠️ **VERY IMPORTANT!** Otherwise, a display bug will occur on the screen after hiding Windows LiveCaptions.

<div align="center">
  <img src="images/speech_recognition.png" alt="Items under speech recognition" width="80%" />
  <br>
  <em style="font-size:80%">Required speech recognition downloads</em>
  <br>
</div>

After configuration, close Windows LiveCaptions and launch LiveCaptions Translator to start using it! 🎉

## Credits & License

- **Modified Edition (`v0.5.1 Beta`)**: Maintained and enhanced by **[@sepuhMazda](https://github.com/sepuhMazda)** ([LiveCaptions-Translator-Private](https://github.com/sepuhMazda/LiveCaptions-Translator-Private)).
- **Original Upstream Project**: Built upon **[SakiRinn/LiveCaptions-Translator](https://github.com/SakiRinn/LiveCaptions-Translator)** created by **[@SakiRinn](https://github.com/SakiRinn)**, **[@A-nony-mous](https://github.com/A-nony-mous)**, and its open-source contributors.
- **License**: Licensed under the [Apache License 2.0](LICENSE). All upstream copyright notices are preserved.
