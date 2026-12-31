<div align="center">

<h1>StarshipFlaps</h1>

<p>Fifteen Starship, OPT, and Space Shuttle-style articulated aerodynamic flaps and dual-axis hinged wings from 2.5 m to 9.0 m RSS class for Kerbal Space Program 1.12.5 with a physics-Jacobian mixer, directional reentry TPS, and switchable planform shapes.</p>

<p>
  <img src="https://img.shields.io/badge/KSP-1.12.5-0f172a?style=flat-square" alt="KSP 1.12.5">
  <img src="https://img.shields.io/badge/version-1.0.0-0284c7?style=flat-square" alt="Version 1.0.0">
  <img src="https://img.shields.io/badge/.NET-4.7.2-1e293b?style=flat-square" alt=".NET 4.7.2">
  <img src="https://img.shields.io/badge/B9PartSwitch-required-334155?style=flat-square" alt="B9PartSwitch required">
  <img src="https://img.shields.io/badge/license-MIT-15803d?style=flat-square" alt="License MIT">
</p>

<p>
  <a href="#overview">Overview</a> |
  <a href="#part-and-variant-catalog">Parts and variants</a> |
  <a href="#skydiver-aerodynamics-and-mixer">Skydiver physics</a> |
  <a href="#flight-modes-and-controls">Modes and controls</a> |
  <a href="#installation">Installation</a> |
  <a href="#building-from-source">Build</a>
</p>

<img src="docs/renders/06-Stack-Context.png" alt="StarshipFlaps mounted on a 5 m launch vehicle stack" width="900">

</div>

## Overview

Stock KSP control surfaces pivot around their chord axis and stall only for airplane flight. Belly-flop descent requires hinged body flaps that fold leeward from `0 deg` to `88 deg` to shift the center of pressure and generate differential drag torque across pitch, roll, and yaw.

StarshipFlaps adds five forward flaps, five aft flaps, and five dual-axis hybrid hinged wings with integrated trailing-edge elevons covering `2.5 m`, `3.75 m`, `5.0 m`, `7.5 m`, and `9.0 m` RSS hulls. Forward flaps switch between seven profiles (including a short-root, wide-wingspan canard and symmetric rectangular/trapezoid profiles for horizontal or vertical mounting), aft flaps switch between six profiles, and hybrid wings switch between five OPT, Space Shuttle double-delta, and clipped swept-trailing-edge silhouettes with articulated `±35 deg` recessed elevons. All fifteen parts share seven ReStock/OPT-matched paint and HRSI thermal-protection finishes across three `.mu` models and ten DDS textures totaling `12.17 MiB` VRAM (zero mesh colliders). `ModuleStarshipFlap` and `ModuleStarshipWingFlap` evaluate real-time rotated 3D blade & elevon forces (blending high-L/D subsonic airfoil glide with Modified Newtonian belly-flop physics), compute a real-time physics-Jacobian mixer for pitch, roll, and yaw, and report live `ITorqueProvider` authority to Stock SAS, MechJeb2 Smart A.S.S., and `StarshipFlapGnc`.

<table>
  <tr>
    <td align="center" width="25%">
      <img src="docs/renders/01-Forward-Shapes-Lineup.png" alt="Forward flap shapes lineup across Block 1, Block 2, Shuttle, Heavy, Wide Canard, Rectangular, and Symmetric Trapezoid" width="100%">
      <br><sub>Seven forward flap profiles</sub>
    </td>
    <td align="center" width="25%">
      <img src="docs/renders/02-Aft-Shapes-Lineup.png" alt="Aft flap shapes lineup across Block 1, Block 2, Shuttle, Heavy, Rectangular, and Symmetric Trapezoid" width="100%">
      <br><sub>Six aft flap profiles</sub>
    </td>
    <td align="center" width="25%">
      <img src="docs/renders/08-Hybrid-Wings-Lineup.png" alt="Dual-axis hybrid hinged wings across Shuttle Double-Delta, OPT Type-B, OPT Type-A Strake, and OPT Type-C Cruiser" width="100%">
      <br><sub>Five OPT/Shuttle hybrid wings + elevons</sub>
    </td>
    <td align="center" width="25%">
      <img src="docs/renders/03-Finishes-Comparison.png" alt="Seven StarshipFlaps paint and thermal protection tile finishes" width="100%">
      <br><sub>Seven finishes including three HRSI TPS tiles</sub>
    </td>
  </tr>
</table>

| Property | Value |
|---|---|
| Target game | Kerbal Space Program 1.12.5 |
| Runtime framework | .NET Framework 4.7.2 |
| Required dependency | `B9PartSwitch` |
| Optional integrations | `TweakScale` (`25%` to `400%` via `free_square`), `FAR` voxel updates, `zzz_Deferred`, `MechJeb2`, `KAL-1000` |
| Actuator speeds | `60 deg/s` on forward flaps, `52 deg/s` on aft flaps |
| Hinge fold range | `0 deg` flat to `88 deg` leeward fold with `>= 8.0 mm` continuous hinge clearance |

## Part and variant catalog

All ten parts live under `Aero`, attach radially (`attachRules = 0,1,0,0,1`), disable stock cube drag (`dragModelType = none`) in favor of live rotated-blade physics, and carry `18 m/s` crash tolerance and `3.0` thermal mass modifier.

| Part ID | Title | Hull class | Scale | Tech node | Block 1 area | Base mass | Base cost | Actuator EC/s |
|---|---|---|---:|---|---:|---:|---:|---:|
| `sf-fwd-25` | SF-25 Forward Aero Flap | `2.5 m` | `0.50x` | `supersonicFlight` | `0.96 m^2` | `0.105 t` | `580` | `0.113` |
| `sf-fwd-375` | SF-37 Forward Aero Flap | `3.75 m` | `0.75x` | `highAltitudeFlight` | `2.17 m^2` | `0.236 t` | `1,290` | `0.253` |
| `sf-fwd-5` | SF-50 Forward Aero Flap | `5.0 m` | `1.00x` | `hypersonicFlight` | `3.85 m^2` | `0.420 t` | `2,300` | `0.450` |
| `sf-fwd-75` | SF-75 Forward Aero Flap | `7.5 m` | `1.50x` | `heavyAerodynamics` | `8.66 m^2` | `0.945 t` | `5,180` | `1.012` |
| `sf-fwd-9` | SF-90 Forward Aero Flap | `9.0 m` RSS | `1.80x` | `heavyAerodynamics` | `12.47 m^2` | `1.361 t` | `7,450` | `1.458` |
| `sf-aft-25` | SF-25 Aft Aero Flap | `2.5 m` | `0.50x` | `supersonicFlight` | `1.85 m^2` | `0.200 t` | `980` | `0.188` |
| `sf-aft-375` | SF-37 Aft Aero Flap | `3.75 m` | `0.75x` | `highAltitudeFlight` | `4.16 m^2` | `0.450 t` | `2,190` | `0.422` |
| `sf-aft-5` | SF-50 Aft Aero Flap | `5.0 m` | `1.00x` | `hypersonicFlight` | `7.40 m^2` | `0.800 t` | `3,900` | `0.750` |
| `sf-aft-75` | SF-75 Aft Aero Flap | `7.5 m` | `1.50x` | `heavyAerodynamics` | `16.65 m^2` | `1.800 t` | `8,780` | `1.688` |
| `sf-aft-9` | SF-90 Aft Aero Flap | `9.0 m` RSS | `1.80x` | `heavyAerodynamics` | `23.98 m^2` | `2.592 t` | `12,640` | `2.430` |
| `sf-wing-25` | SF-25 Hybrid Hinged Wing | `2.5 m` / Mk2 | `0.50x` | `supersonicFlight` | `4.04 m^2` | `0.463 t` | `1,950` | `0.275` |
| `sf-wing-375` | SF-37 Hybrid Hinged Wing | `3.75 m` / Mk3 / OPT-J | `0.75x` | `highAltitudeFlight` | `9.08 m^2` | `1.041 t` | `4,390` | `0.619` |
| `sf-wing-5` | SF-50 Hybrid Hinged Wing | `5.0 m` / OPT-K | `1.00x` | `hypersonicFlight` | `16.15 m^2` | `1.850 t` | `7,800` | `1.100` |
| `sf-wing-75` | SF-75 Hybrid Hinged Wing | `7.5 m` Heavy | `1.50x` | `heavyAerodynamics` | `36.34 m^2` | `4.163 t` | `17,550` | `2.475` |
| `sf-wing-9` | SF-90 Hybrid Hinged Wing | `9.0 m` RSS | `1.80x` | `heavyAerodynamics` | `52.33 m^2` | `5.994 t` | `25,270` | `3.564` |

### Switchable planform shapes (`flapShape`)

Dimensions below list the `5.0 m` `scale = 1.0` class; all other sizes scale area by `scale^2`. `Rect` and `Trapezoid` are longitudinally mirror-symmetric with double-bevel RCC edges and `CoP_y = 0`, allowing clean horizontal (body flap / airbrake) or vertical (fin / side flap) mounting.

| Shape | Forward root x reach and area | Forward mass / cost | Aft root x reach and area | Aft mass / cost |
|---|---|---|---|---|
| `Block1` | `3.45 x 1.62 m`, `3.85 m^2` | Baseline | `4.55 x 2.40 m`, `7.40 m^2` | Baseline |
| `Block2` | `2.90 x 1.32 m`, `2.75 m^2` | `-22%` / `-18%` | `4.35 x 2.20 m`, `6.35 m^2` | `-13%` / `-10%` |
| `Shuttle` | `3.10 x 1.55 m`, `3.40 m^2` | `-8%` / `+5%` | `4.70 x 2.55 m`, `8.10 m^2` | `+8%` / `+10%` |
| `Heavy` | `3.70 x 1.90 m`, `5.10 m^2` | `+28%` / `+24%` | `4.85 x 2.85 m`, `9.80 m^2` | `+28%` / `+25%` |
| `WideCanard` | `1.95 x 2.45 m`, `3.20 m^2` | `-12%` / `+4%` | *(Forward only)* | — |
| `Rect` | `2.60 x 1.65 m`, `3.55 m^2` | `-5%` / `-6%` | `3.80 x 2.35 m`, `7.75 m^2` | `+4%` / `-4%` |
| `Trapezoid` | `3.10 x 1.70 m`, `3.45 m^2` | `-8%` / `-4%` | `4.40 x 2.45 m`, `7.30 m^2` | `-2%` / `-2%` |

#### Dual-axis Hybrid Hinged Wing profiles (`sf-wing-*`, `5.0 m` reference class)

| Shape | Root x Reach | Main Wing + Elevon Area (calibrated) | Mass / Cost | Inspiration |
|---|---|---:|---|---|
| `ShuttleDelta` | `6.80 x 4.10 m` | `12.70 + 3.45 = 16.15 m^2` | Baseline | Space Shuttle double-delta + full-span recessed elevon |
| `OptDelta` | `6.40 x 4.50 m` | `14.90 + 3.25 = 18.15 m^2` | `+10%` / `+12%` | OPT Type-B swept wing with recessed elevon bay |
| `OptStrake` | `6.60 x 2.95 m` | `9.80 + 1.85 = 11.65 m^2` | `-24%` / `-18%` | OPT Type-A high-speed clipped strake-delta |
| `OptCruiser` | `7.20 x 5.30 m` | `18.40 + 4.40 = 22.80 m^2` | `+34%` / `+32%` | OPT Type-C heavy cranked LERX orbital glider |
| `StarClip` | `6.40 x 3.15 m` | `12.25 + 1.45 = 13.70 m^2` | `-14%` / `-10%` | Clipped vertical-tip delta with 14° forward-swept trailing edge & parallel angled elevon |

### Seven switchable finishes and TPS protection (`flapFinish`)

| Finish | TPS tiles | Internal / windward / leeward skin max | Emissivity | Conduction mult | Skin thermal mass | Mass and cost delta |
|---|---|---|---:|---:|---:|---|
| `ReStockWhite` | No | `2400 / 2600 / 2500 K` | `0.60` | `0.50` | `1.00` | Baseline |
| `ReStockWhiteTPS` | Yes | `2600 / 3500 / 2600 K` | `0.94` | `0.18` | `1.60` | `+11 kg/m^2`, `+28%` cost |
| `StainlessTPS` | Yes | `2650 / 3500 / 2750 K` | `0.94` | `0.18` | `1.60` | `+11 kg/m^2`, `+30%` cost |
| `DarkGraphiteTPS` | Yes | `2600 / 3500 / 2600 K` | `0.94` | `0.18` | `1.60` | `+11 kg/m^2`, `+28%` cost |
| `StainlessBare` | No | `2500 / 2750 / 2750 K` | `0.55` | `0.45` | `1.15` | `+0`, `+6%` cost |
| `DarkGraphite` | No | `2400 / 2600 / 2500 K` | `0.72` | `0.48` | `1.05` | Baseline |
| `OrangeSoyuz` | No | `2400 / 2600 / 2500 K` | `0.62` | `0.50` | `1.00` | Baseline |

## Skydiver aerodynamics and mixer

```mermaid
flowchart LR
    Air[Relative airflow and vessel CoM] --> Jac[Evaluate 3D torque r x L plus D at trim, max fold, and min fold]
    Jac --> Mix[Two-branch Jacobian mixer for Pitch, Roll, and diagonal X-mixed Yaw]
    Mix --> Slew[EC-aware slew at 60 or 52 deg/s]
    Slew --> Force[Apply lift and drag at rotated blade CoP plus F12 aero arrows]
    Jac --> SAS[Report ITorqueProvider authority in Skydiver mode to SAS and MechJeb2]
```

### Real-time rotated-blade physics

In `FixedUpdate`, `ModuleStarshipFlap` evaluates stock `PhysicsGlobals.GetLiftingSurfaceCurve("Default")` across `0 deg` to `90 deg` angle of attack against the rotated blade normal and shifting center of pressure `(_hingeLocalPos + hingeRot * _activeBladeCopLocal) * liveScale`. It scales aerodynamic area by `liveScale^2` so B9 shape switching and TweakScale stay consistent. Submerged drag and lift plus `F12` aerodynamic overlay arrows work natively.

### Two-branch physics-Jacobian mixer

Instead of hardcoding hinge signs, each flap computes actual 3D aerodynamic torque `r x (L + D)` in `ReferenceTransform` space at `baseTrim`, full fold (`thetaMax`), and full extension (`thetaMin`). Comparing both branches automatically drives push-pull pitch and roll as well as diagonal X-mixing yaw, where folding one opposing diagonal pair toward `85 deg` drops lateral force while the other diagonal holds peak drag. In `Skydiver` mode under real airflow, `ITorqueProvider` reports `85%` conservative torque bounds directly to Stock SAS and MechJeb2.

### Actuator power, directional TPS, and positive-winding mirroring

- **Graceful EC scaling.** Actuators draw `actuatorEcRate * liveScale^2 * slewFraction * dt` from `ALL_VESSEL` ElectricCharge. On brownout, slew speed degrades down to `20%` (`0.20 + 0.80 * got / req`) rather than locking solid.
- **Directional reentry thermal limits.** Above `Mach 2.5` on TPS variants, flying with the tiled windward side forward holds `3500 K` skin tolerance, while exposing the unprotected leeward side (`windwardDot < -0.50`) interpolates `skinMaxTemp` down to `2600 K` or `2750 K`. Leading-edge blackbody glow ramps via `MaterialPropertyBlock` from `750 K` to `3100 K`.
- **Positive-winding mirror cache.** `StarshipFlapMirrorCache` detects ventral SPH or VAB belly orientation automatically and caches Z-reflected meshes with reversed triangle winding and negated `tangent.w` so Stock and `zzz_Deferred` normal maps shade accurately without inverting lighting. `OnWillBeCopied` and `OnWasCopied` protect Alt-click and symmetry copies from mesh pollution.

## Flight modes and controls

| Mode | Default fold behavior | Control authority |
|---|---|---|
| `Ascent` | Stows flat at `0 deg`. | Locked during powered climb. |
| `Skydiver` | Centers at `Skydiver Trim` (`45 deg` default, `5` to `80 deg`) plus or minus `Control Authority` (`40 deg` default, `0` to `45 deg`). | Full pitch, roll, and diagonal X-mixed yaw with live `ITorqueProvider`. |
| `Flip` | Detects each flap's offset relative to `vessel.CurrentCoM`, folds forward flaps to `85 deg`, and extends aft flaps to `5 deg`. | Disables pitch command and caps roll and yaw damping to `25 deg` for rapid landing flip. |
| `Folded` | Holds `88 deg` leeward fold. | Stowed for aerobraking or high-speed punch-through. |
| `Manual` | Tracks `Manual Fold Angle` (`0` to `88 deg`), exposed as a `KSPAxisField` for `KAL-1000` robotics controllers. | Direct curve or slider control. |

Additional PAW controls include per-axis `Pitch`, `Roll`, and `Yaw` toggles, Editor `Preview Fold`, `Cycle Mirror Side`, and symmetry-synced `Swap Belly TPS Direction`. Five action groups bind `Ascent`, `Skydiver`, `Flip Maneuver`, `Full Fold`, and `Cycle Next`.

## Installation

1. Install [B9PartSwitch](https://github.com/blowfishpro/B9PartSwitch).
2. Install `ModuleManager` and `TweakScale` if you want continuous `25%` to `400%` rescaling.
3. Download the latest release archive from [GitHub Releases](https://github.com/rafonium/StarshipFlaps/releases) and extract `StarshipFlaps` into `GameData/`.

## Building from source

Targets `.NET Framework 4.7.2` against KSP 1.12.5 core assemblies with zero third-party DLL compile dependencies.

From the `ksp-mod-dev` workspace root:

```powershell
.\ksp-dev.cmd build StarshipFlaps -Configuration Release
```

## License

Released under the [MIT License](LICENSE). Copyright 2026 rafonium.
