<div align="center">

<h1>StarshipFlaps</h1>

<p>Fifteen Starship, OPT, and Space Shuttle articulated aerodynamic flaps and dual-axis hybrid hinged wings from 2.5 m to 9.0 m RSS class for Kerbal Space Program 1.12.5 with Modified Newtonian and hybrid glide physics, a physics-Jacobian mixer, closed-loop Flap Precision GNC, and directional reentry TPS.</p>

<p>
  <img src="https://img.shields.io/badge/KSP-1.12.5-0f172a?style=flat-square" alt="KSP 1.12.5">
  <img src="https://img.shields.io/badge/version-1.0.0-0284c7?style=flat-square" alt="Version 1.0.0">
  <img src="https://img.shields.io/badge/.NET-4.7.2-1e293b?style=flat-square" alt=".NET 4.7.2">
  <img src="https://img.shields.io/badge/B9PartSwitch-required-334155?style=flat-square" alt="B9PartSwitch required">
  <img src="https://img.shields.io/badge/15%20parts-2.5m%20to%209m%20RSS-0284c7?style=flat-square" alt="15 parts 2.5 m to 9 m RSS">
  <img src="https://img.shields.io/badge/license-MIT-15803d?style=flat-square" alt="License MIT">
</p>

<p>
  <a href="#overview">Overview</a> |
  <a href="#part-and-variant-catalog">Parts and variants</a> |
  <a href="#aerodynamics-mixer-and-flap-gnc">Physics and GNC</a> |
  <a href="#flight-modes-and-controls">Modes and controls</a> |
  <a href="#installation">Installation</a> |
  <a href="#building-from-source">Build</a>
</p>

<img src="docs/renders/06-Stack-Context.png" alt="StarshipFlaps mounted on a 5 m launch vehicle stack" width="900">

</div>

## Overview

Stock KSP control surfaces pivot around their chord axis for conventional airplane flight. Belly-flop reentry requires hinged body flaps that fold leeward from `0 deg` to `88 deg` to shift the center of pressure and generate differential drag torque across pitch, roll, and yaw.

StarshipFlaps adds five forward flaps, five aft flaps, and five dual-axis hybrid hinged wings with recessed `±35 deg` trailing-edge elevons across `2.5 m`, `3.75 m`, `5.0 m`, `7.5 m`, and `9.0 m` RSS hull classes. Forward flaps switch between seven planform shapes including a wide-span canard and symmetric horizontal or vertical profiles, aft flaps switch between six profiles, and hybrid wings switch between five Space Shuttle, OPT, and clipped delta silhouettes. All fifteen parts share seven ReStock and OPT-matched paint and HRSI thermal-protection finishes across three `.mu` models and ten DDS textures totaling `12.17 MiB` VRAM with zero mesh colliders.

<table>
  <tr>
    <td align="center" width="25%">
      <img src="docs/renders/01-Forward-Shapes-Lineup.png" alt="Seven forward flap profiles" width="100%">
      <br><sub>Seven forward flap profiles</sub>
    </td>
    <td align="center" width="25%">
      <img src="docs/renders/02-Aft-Shapes-Lineup.png" alt="Six aft flap profiles" width="100%">
      <br><sub>Six aft flap profiles</sub>
    </td>
    <td align="center" width="25%">
      <img src="docs/renders/08-Hybrid-Wings-Lineup.png" alt="Five OPT and Space Shuttle dual-axis hybrid hinged wings with recessed elevons" width="100%">
      <br><sub>Five hybrid wings and elevons</sub>
    </td>
    <td align="center" width="25%">
      <img src="docs/renders/03-Finishes-Comparison.png" alt="Seven paint and HRSI thermal protection finishes" width="100%">
      <br><sub>Seven paint and HRSI TPS finishes</sub>
    </td>
  </tr>
</table>

| Property | Value |
|---|---|
| Target game | Kerbal Space Program 1.12.5 on `.NET Framework 4.7.2` |
| Required dependency | `B9PartSwitch` |
| Optional integrations | `TweakScale` `25%` to `400%` via `free_square`, `FAR` / `FARRedux` voxel exclusion, `VectorHUD`, `VectorTrajectories`, `VectorAeroLab`, `MechJeb2`, `KAL-1000`, `zzz_Deferred` |
| Flap actuator speeds | `60 deg/s` forward, `52 deg/s` aft, boosting to at least `78 deg/s` during active `Skydiver` and `Flip` control |
| Hybrid wing actuator speeds | `42 deg/s` root fold hinge (`0` to `88 deg`), `120 deg/s` recessed elevon (`±35 deg`) |
| Hinge clearance | Continuous `>= 8.0 mm` mechanical clearance across full travel |

## Part and variant catalog

All fifteen parts live under `Aero`, attach radially (`attachRules = 0,1,0,0,1`), disable stock cube drag (`dragModelType = none`) in favor of live rotated-blade physics, exclude all moving blade and elevon transforms from FAR voxelization via `Patches/StarshipFlaps_FAR.cfg` so FAR voxelizes only the stationary root fairing, and carry `18 m/s` crash tolerance and `3.0` thermal mass modifier.

| Part ID | Title | Hull class | Scale | Tech node | Base mass | Base cost | Actuator EC/s |
|---|---|---|---:|---|---:|---:|---:|
| `sf-fwd-25` | SF-25 Forward Aero Flap | `2.5 m` | `0.50x` | `supersonicFlight` | `0.105 t` | `580` | `0.113` |
| `sf-fwd-375` | SF-37 Forward Aero Flap | `3.75 m` | `0.75x` | `highAltitudeFlight` | `0.236 t` | `1,290` | `0.253` |
| `sf-fwd-5` | SF-50 Forward Aero Flap | `5.0 m` | `1.00x` | `hypersonicFlight` | `0.420 t` | `2,300` | `0.450` |
| `sf-fwd-75` | SF-75 Forward Aero Flap | `7.5 m` | `1.50x` | `heavyAerodynamics` | `0.945 t` | `5,180` | `1.012` |
| `sf-fwd-9` | SF-90 Forward Aero Flap | `9.0 m` RSS | `1.80x` | `heavyAerodynamics` | `1.361 t` | `7,450` | `1.458` |
| `sf-aft-25` | SF-25 Aft Aero Flap | `2.5 m` | `0.50x` | `supersonicFlight` | `0.200 t` | `980` | `0.188` |
| `sf-aft-375` | SF-37 Aft Aero Flap | `3.75 m` | `0.75x` | `highAltitudeFlight` | `0.450 t` | `2,190` | `0.422` |
| `sf-aft-5` | SF-50 Aft Aero Flap | `5.0 m` | `1.00x` | `hypersonicFlight` | `0.800 t` | `3,900` | `0.750` |
| `sf-aft-75` | SF-75 Aft Aero Flap | `7.5 m` | `1.50x` | `heavyAerodynamics` | `1.800 t` | `8,780` | `1.688` |
| `sf-aft-9` | SF-90 Aft Aero Flap | `9.0 m` RSS | `1.80x` | `heavyAerodynamics` | `2.592 t` | `12,640` | `2.430` |
| `sf-wing-25` | SF-25 Hybrid Hinged Wing | `2.5 m` / Mk2 | `0.50x` | `supersonicFlight` | `0.463 t` | `1,950` | `0.275` |
| `sf-wing-375` | SF-37 Hybrid Hinged Wing | `3.75 m` / Mk3 / OPT-J | `0.75x` | `highAltitudeFlight` | `1.041 t` | `4,390` | `0.619` |
| `sf-wing-5` | SF-50 Hybrid Hinged Wing | `5.0 m` / OPT-K | `1.00x` | `hypersonicFlight` | `1.850 t` | `7,800` | `1.100` |
| `sf-wing-75` | SF-75 Hybrid Hinged Wing | `7.5 m` Heavy | `1.50x` | `heavyAerodynamics` | `4.163 t` | `17,550` | `2.475` |
| `sf-wing-9` | SF-90 Hybrid Hinged Wing | `9.0 m` RSS | `1.80x` | `heavyAerodynamics` | `5.994 t` | `25,270` | `3.564` |

### Switchable planform shapes (`flapShape`)

Dimensions below list the `5.0 m` reference class (`scale = 1.0`). Other hull sizes scale area by `scale^2`. `Rect` and `Trapezoid` are longitudinally symmetric with double-bevel RCC edges and `CoP_y = 0` for horizontal body flaps, airbrakes, or vertical fins.

| Shape | Forward root x reach and calibrated area | Forward mass / cost | Aft root x reach and calibrated area | Aft mass / cost |
|---|---|---|---|---|
| `Block1` | `3.45 x 1.62 m`, `5.00 m^2` | Baseline | `4.55 x 2.40 m`, `9.60 m^2` | Baseline |
| `Block2` | `2.90 x 1.32 m`, `3.85 m^2` | `-22%` / `-18%` | `4.35 x 2.20 m`, `8.40 m^2` | `-13%` / `-10%` |
| `Shuttle` | `3.10 x 1.55 m`, `4.50 m^2` | `-8%` / `+5%` | `4.70 x 2.55 m`, `10.40 m^2` | `+8%` / `+10%` |
| `Heavy` | `3.70 x 1.90 m`, `6.40 m^2` | `+28%` / `+24%` | `4.85 x 2.85 m`, `12.60 m^2` | `+28%` / `+25%` |
| `WideCanard` | `1.95 x 2.45 m`, `4.25 m^2` | `-12%` / `+4%` | Forward only | None |
| `Rect` | `2.60 x 1.65 m`, `4.70 m^2` | `-5%` / `-6%` | `3.80 x 2.35 m`, `10.05 m^2` | `+4%` / `-4%` |
| `Trapezoid` | `3.10 x 1.70 m`, `4.50 m^2` | `-8%` / `-4%` | `4.40 x 2.45 m`, `9.45 m^2` | `-2%` / `-2%` |

#### Dual-axis hybrid hinged wing profiles (`sf-wing-*`, `5.0 m` class)

| Shape | Root x reach | Main wing plus elevon area | Mass / cost | Silhouette |
|---|---|---:|---|---|
| `ShuttleDelta` | `6.80 x 4.10 m` | `12.70 + 3.45 = 16.15 m^2` | Baseline | Space Shuttle double-delta with full-span recessed elevon |
| `OptDelta` | `6.40 x 4.50 m` | `14.90 + 3.25 = 18.15 m^2` | `+10%` / `+12%` | OPT Type-B swept wing with recessed elevon bay |
| `OptStrake` | `6.60 x 2.95 m` | `9.80 + 1.85 = 11.65 m^2` | `-24%` / `-18%` | OPT Type-A high-speed clipped strake-delta |
| `OptCruiser` | `7.20 x 5.30 m` | `18.40 + 4.40 = 22.80 m^2` | `+34%` / `+32%` | OPT Type-C heavy cranked LERX orbital glider |
| `StarClip` | `6.40 x 3.15 m` | `12.25 + 1.45 = 13.70 m^2` | `-14%` / `-10%` | Clipped vertical-tip delta with 14 deg forward-swept trailing edge |

### Seven switchable finishes and TPS protection (`flapFinish`)

| Finish | TPS tiles | Internal / windward / leeward skin max | Emissivity | Conduction | Skin thermal mass | Mass and cost delta |
|---|---|---|---:|---:|---:|---|
| `ReStockWhite` | No | `2400 / 2600 / 2500 K` | `0.60` | `0.50` | `1.00` | Baseline |
| `ReStockWhiteTPS` | Yes | `2600 / 3500 / 2600 K` | `0.94` | `0.18` | `1.60` | `+11 kg/m^2`, `+28%` cost |
| `StainlessTPS` | Yes | `2650 / 3500 / 2750 K` | `0.94` | `0.18` | `1.60` | `+11 kg/m^2`, `+30%` cost |
| `DarkGraphiteTPS` | Yes | `2600 / 3500 / 2600 K` | `0.94` | `0.18` | `1.60` | `+11 kg/m^2`, `+28%` cost |
| `StainlessBare` | No | `2500 / 2750 / 2750 K` | `0.55` | `0.45` | `1.15` | `+0`, `+6%` cost |
| `DarkGraphite` | No | `2400 / 2600 / 2500 K` | `0.72` | `0.48` | `1.05` | Baseline |
| `OrangeSoyuz` | No | `2400 / 2600 / 2500 K` | `0.62` | `0.50` | `1.00` | Baseline |

## Aerodynamics, mixer, and flap GNC

```mermaid
flowchart LR
    Air[Relative airflow, FAR or Stock Q,\nand vessel CoM] --> Phys[Modified Newtonian + Flat-Plate\nor Hybrid Wing/Elevon 3D panels]
    GNC[StarshipFlapGnc 50 Hz\nMechJeb2 or StarshipFlapGuidanceAPI\nQ-scheduled PD + Auto-Trim] --> Mix[Full-Authority Two-Branch Jacobian Mixer\nPitch, Roll, and X-Mixed Yaw]
    Phys --> Mix
    Mix --> Slew[EC-aware slew\n60/52/78+ deg/s flaps, 42/120 deg/s wings]
    Slew --> Force[Apply 3D lift and drag at shifting CoP\nplus F12 aero arrows and ITorqueProvider]
```

- **Modified Newtonian and hybrid wing aerodynamics.** `ModuleStarshipFlap` evaluates monotonic Modified Newtonian flat-plate normal force `F_n = q_kPa * A_m2 * Cn(Mach) * sin(theta)^p(Mach) * dragMultiplier * aeroStrength` where `Cn(Mach)` ramps from `1.28` subsonic through `1.65` transonic to `1.84` hypersonic at `Mach >= 10`, `p(Mach)` blends `1.35` to `2.00`, tangential skin friction is `0.025`, and low-AoA attached circulation lift applies below `33 deg` and `Mach 2.0`. `ModuleStarshipWingFlap` blends high-L/D attached airfoil glide with Modified Newtonian belly-flop physics across separate Main Wing and Recessed Elevon 3D panels. Both modules fall back automatically to `vessel.dynamicPressurekPa` when FAR zeroes `part.dynamicPressurekPa`.
- **Full-authority two-branch physics-Jacobian mixer.** Each surface computes exact 3D aerodynamic torque `r x (L + D)` in `ReferenceTransform` space at trim, full fold, and full extension, driving each branch `0%` to `100%` of its available travel for push-pull pitch, roll, and diagonal X-mixed yaw while reporting `ITorqueProvider` authority to Stock SAS and MechJeb2.
- **Closed-loop Flap Precision GNC.** `StarshipFlapGnc` is a `50 Hz`, `0 B/frame` `VesselModule` that reflects MechJeb2's attitude controller and accepts external targets via `StarshipFlapGuidanceAPI` methods `SetExternalTargetDirection`, `ClearExternalTarget`, and `TryGetGncStatus` for VectorHUD `TRJ GUID`, VectorTrajectories, or kOS. It runs Q-scheduled rate-limited PD normalization at `16 deg/s` pitch, `24 deg/s` roll, and `14 deg/s` yaw against live flap torque and `vessel.MOI`, integrates anti-windup Forward/Aft Auto-Trim up to `±0.65` pitch and `±0.25` roll, and yields per-axis whenever manual WASD input exceeds `0.05`.
- **Actuator power, directional TPS, and mirror cache.** Actuators scale EC draw by `liveScale^2 * slewFraction * dt` and degrade down to `20%` slew speed on brownout. Above `Mach 2.5`, TPS variants hold `3500 K` windward while interpolating `skinMaxTemp` down to `2600` or `2750 K` if the leeward face is exposed (`windwardDot < -0.50`), with blackbody glow ramping from `750 K` to `3100 K`. `StarshipFlapMirrorCache` caches positive-winding Z-reflected meshes with negated `tangent.w` for Stock and `zzz_Deferred` normal shading.

## Flight modes and controls

| Mode | Availability | Default behavior |
|---|---|---|
| `Ascent` | Flaps and Wings | Stows flat at `0 deg` on flaps, or configurable `0` to `88 deg` stow on wings. |
| `Glide` | Hybrid Wings (default) | Wing fold `0` to `25 deg`, active `±35 deg` elevons, plus toggleable `-16 deg` Landing Flaps deploy. |
| `Feather` | Hybrid Wings | SpaceShipTwo-style `20` to `88 deg` feather brake (`65 deg` default) with active elevons. |
| `Skydiver` | Flaps and Wings | Centers at `40 deg` trim (`42 deg` flap authority, `40 deg` wing authority) with `Locked`, `Trim Assist`, or `Full Hybrid` wing elevon modes. |
| `Flip` | Flaps and Wings | Folds forward surfaces to `85 deg`, extends aft surfaces to `3 deg`, disables pitch command, and caps roll/yaw damping to `28 deg`. |
| `Folded` | Flaps and Wings | Stows at `88 deg` leeward fold for aerobraking or punch-through. |
| `Manual` | Flaps and Wings | Exposes `manualFoldAngle` (`0` to `88 deg`) and `manualElevonAngle` (`±35 deg`) as `KSPAxisField` for `KAL-1000`. |

Additional PAW controls include `Aero Strength` from `0.50x` to `2.50x`, `Flap Precision GNC` in `Auto MJ2/TRJ` or `Manual / SAS` mode, live `GNC Status`, per-axis `Pitch`/`Roll`/`Yaw` toggles, Editor `Preview Fold`, `Cycle Mirror Side`, `Swap Belly TPS Direction`, `5` flap action groups, and `8` hybrid wing action groups.

## Installation

1. Install [B9PartSwitch](https://github.com/blowfishpro/B9PartSwitch).
2. Install `ModuleManager` for automatic `FAR` / `FARRedux` voxel exclusion (`StarshipFlaps_FAR.cfg`) and optional `TweakScale` (`StarshipFlaps_TweakScale.cfg`).
3. Download the latest release archive from [GitHub Releases](https://github.com/rafonium/StarshipFlaps/releases) and extract `StarshipFlaps` into `GameData/`.

## Building from source

Targets `.NET Framework 4.7.2` against KSP 1.12.5 core assemblies with zero third-party DLL compile dependencies.

From the `ksp-mod-dev` workspace root:

```powershell
.\ksp-dev.cmd build StarshipFlaps -Configuration Release
```

## License

Released under the [MIT License](LICENSE). Copyright 2026 rafonium.
