# SingleDog - Slay the Spire 2 Solo Squad Mod

**Solo Squad Mode** - Control multiple characters by yourself in Slay the Spire 2. Build your squad and challenge the Spire!

[![Version](https://img.shields.io/badge/version-v0.0.1-blue.svg)](https://github.com/yourusername/SingleDog)
[![Game](https://img.shields.io/badge/game-Slay%20the%20Spire%202-orange.svg)](https://store.steampowered.com/app/3118050/Slay_the_Spire_2/)
[![License](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

## Introduction

SingleDog is a mod for Slay the Spire 2 that allows players to control a squad of **up to 4 characters** in single-player mode. Each character has independent:

- Health and energy
- Hand, draw pile, and discard pile
- Class abilities and skills

Squad members **share gold**, making strategic resource allocation and turn order crucial for victory!

## Features

### Squad Combat System
- **Multi-character Control**: Control multiple characters simultaneously during combat
- **Turn Switching**: Freely switch between characters during your turn
- **Independent States**: Each character has independent deck, health, and status effects

### Smooth Character Switching
- Quick switching between squad members using hotkeys
- Smart camera follows the currently controlled character
- Automatic status check for all members at end of turn

### Resource Sharing
- Squad members **share a gold pool**
- Unified shop purchasing
- Reward distribution controlled by the leader

### Squad Survival Mechanics
- The game continues if one character dies
- Combat continues as long as any member is alive
- Only total squad wipe results in defeat

## Installation

### Requirements
- Slay the Spire 2 base game
- Game version: v0.99.1 or compatible

### Installation Steps

1. **Download the latest version**
   - Download `SingleDog.zip` from the [Releases](../../releases) page

2. **Install to mods folder**
   ```
   Copy the extracted SingleDog folder to:
   
   Windows:
   C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2\mods\
   
   Or your custom Steam library path
   ```

3. **Launch the game**
   - Confirm SingleDog is enabled in the Mods option from the main menu
   - Start a new game to experience squad mode

## Usage

### Basic Controls

| Action | Key | Description |
|--------|-----|-------------|
| Switch to next character | `Tab` / `Q` | Switch to next alive character in squad |
| Switch to previous character | `Shift+Tab` / `E` | Switch to previous alive character in squad |
| End current character turn | Click End Turn button | Current character ends action, wait for other squad members |

### Combat Flow

1. **Turn Start** - All alive characters reset energy and draw cards
2. **Select Character** - Use hotkeys to select which character to control
3. **Play Phase** - Current character can play cards and use potions normally
4. **Switch Character** - Switch to other characters when out of energy or changing strategy
5. **End Turn** - Enemy turn begins after all characters have ended their turns

### Squad Panel

- Squad member status overview displayed at top or side of screen
- Click portraits or health bars to quickly switch characters
- Characters who have ended their turn have special indicators

## Technical Architecture

### Core Technologies
- **C# / .NET 9.0** - Primary development language
- **Godot 4.5** - Game engine
- **Harmony** - Runtime patching framework

### Key Design
- **Single Player Multi-Slot Architecture**: Leverages native single-player mechanics, implements multiple characters through data layer
- **State Sync Bridge**: `CharacterSlot` real-time synchronization with native `Player`
- **Turn Interception System**: Hijacks end-turn logic to implement squad rotation mechanics

## Contributing

Issues and Pull Requests are welcome!

### Development Environment Setup

1. Clone the repository
   ```bash
   git clone https://github.com/yourusername/SingleDog.git
   ```

2. Configure game paths
   - Modify `SteamLibraryPath` or `GodotPath` in `SingleDog.csproj`

3. Build the project
   ```bash
   dotnet build
   ```

## License

This project is licensed under the [MIT License](LICENSE).

## Acknowledgments

- [Slay the Spire 2](https://store.steampowered.com/app/3118050/Slay_the_Spire_2/) - The excellent base game
- [Harmony](https://github.com/pardeike/Harmony) - Powerful runtime patching framework
- [Godot Engine](https://godotengine.org/) - Open source game engine

---

**Note**: This mod is a third-party work and is not affiliated with the official Slay the Spire development team (Mega Crit).
