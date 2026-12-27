# StarshipFlaps

StarshipFlaps adds 10 forward and aft aerodynamic control flaps across 2.5 m to 9.0 m rocket classes for Kerbal Space Program 1.12.5. The flaps support hypersonic belly-flop reentry, four-flap skydiver control with manual WASD, Stock SAS, and MechJeb2, and rapid tail-down landing flips.

![Forward flap profiles](docs/renders/01-Forward-Shapes-Lineup.png)
![Aft flap profiles](docs/renders/02-Aft-Shapes-Lineup.png)
![Seven Stock, ReStock, and Shuttle TPS finishes](docs/renders/03-Finishes-Comparison.png)
![Paired 5.0 m stack windward and leeward context](docs/renders/06-Stack-Context.png)

## Parts included

All 10 parts appear in the `Aero` category and support native TweakScale scaling (`free_square`, 25% to 400%). `ModuleStarshipFlap` reads live linear model scale so aerodynamic area (`s^2`), center-of-pressure lever arm (`s`), and actuator ElectricCharge draw (`s^2`) remain accurate when combining TweakScale and B9PartSwitch.

| Rocket class | Forward flap | Block 1 area | Base mass | Aft flap | Block 1 area | Base mass |
|---|---|---:|---:|---|---:|---:|
| 2.5 m | `sf-fwd-25` | 0.96 m^2 | 0.11 t | `sf-aft-25` | 1.85 m^2 | 0.20 t |
| 3.75 m | `sf-fwd-375` | 2.17 m^2 | 0.24 t | `sf-aft-375` | 4.16 m^2 | 0.45 t |
| 5.0 m | `sf-fwd-5` | 3.85 m^2 | 0.42 t | `sf-aft-5` | 7.40 m^2 | 0.80 t |
| 7.5 m | `sf-fwd-75` | 8.66 m^2 | 0.95 t | `sf-aft-75` | 16.65 m^2 | 1.80 t |
| 9.0 m (RSS) | `sf-fwd-9` | 12.47 m^2 | 1.36 t | `sf-aft-9` | 23.98 m^2 | 2.58 t |

## Profiles and finishes

Four aerodynamic silhouettes are switchable through `B9PartSwitch` (`Flap Profile`):

- **Block 1 (Classic).** Tapered Starship Block 1 forward and aft outlines with windward hinge covers.
- **Block 2 (Refined).** Swept compact profiles with reduced thermal area and tighter hinge shrouds.
- **Orbiter Delta.** Clipped-delta outlines with thick rounded RCC leading edges matching Mk3 spaceplanes.
- **Heavy Entry.** Broad-chord braking flaps for high-energy planetary and RSS atmospheric entry.

Seven finishes are switchable through `B9PartSwitch` (`Finish & TPS`):

- **ReStock White** (2600 K skin)
- **ReStock White + Shuttle TPS** (3500 K skin, `emissiveConstant = 0.94`, `skinInternalConductionMult = 0.18`, matched to Mk3ShuttleTPS HRSI tiles and RCC leading edges)
- **Stainless + Shuttle TPS** (brushed stainless leeward, 3500 K HRSI and RCC windward tiles)
- **Dark Graphite + Shuttle TPS** (dark graphite leeward, 3500 K HRSI and RCC windward tiles)
- **Bare Stainless** (2750 K skin, matched to ReStock Metal and HotStage)
- **ReStock Dark Graphite** (2600 K skin)
- **ReStock Orange and Olive** (2600 K skin)

## Flight control and performance

- **Four-flap aerodynamic mixer.** `ModuleStarshipFlap` calculates 0 to 90 degree angle-of-attack lift and drag on the rotating flap normal and shifting center of pressure. It maps `vessel.ctrlState` to differential pitch, roll, and diagonal X-mixing yaw.
- **Stock SAS and MechJeb2 integration.** `ITorqueProvider` reports live aerodynamic torque per axis from dynamic pressure and center-of-mass lever arm so Stock SAS and MechJeb2 hold attitude without oscillation.
- **Flight modes.** Switch between `Ascent (Stowed)`, `Skydiver (Active)`, `Flip (Pitch Up)`, `Full Fold`, and `Manual` from the right-click menu, Action Groups, or KAL-1000 axes.
- **Automatic VAB and SPH mirroring.** Inverted symmetry counterparts reflect with positive winding to preserve tangent-space normal maps in stock rendering and `zzz_Deferred`, with `Cycle Mirror Side`, `Swap Belly TPS Direction`, and `Preview Fold` controls.
- **Rendering and CPU budget.** Two `.mu` models (`sf-flap-forward.mu` and `sf-flap-aft.mu`) cover all 10 parts at 1,130 to 1,322 active triangles, 2 draw calls, 2 primitive `BoxCollider` components, 12.17 MiB total DDS VRAM, and 0 B per-frame GC allocation. Reentry thermal glow runs on `MaterialPropertyBlock` between 750 K and 3100 K.

## Requirements and installation

Required:

- Kerbal Space Program 1.12.5
- B9PartSwitch

Optional:

- ModuleManager and TweakScale (activates `Patches/StarshipFlaps_TweakScale.cfg`)

Installation:

1. Download `StarshipFlaps.zip` from [GitHub Releases](https://github.com/rafonium/StarshipFlaps/releases).
2. Extract `GameData/StarshipFlaps/` into `<KSP>/GameData/`.

## Building from source

Compile `src/StarshipFlaps.csproj` targeting `.NET Framework 4.7.2` against KSP 1.12.5 managed assemblies with `<Private>false</Private>` on all KSP and Unity references.

## License

MIT License. See [LICENSE](LICENSE).
