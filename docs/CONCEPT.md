# Tecton — product concept

*The founding brief (Tom, December 2026), kept as written. Originally titled "Architectural Studio".*

## Concept

A standalone C# application for creating game-ready buildings, architectural structures and complete man-made environments, building upon the capabilities of BadBuilding.

The application combines procedural generation, assisted architectural design and fully handcrafted authoring. It should make creating architecture substantially more convenient than using a general-purpose 3D modelling application, without restricting the user to predefined building shapes or templates.

The scope ranges from a single shed, fence or bus shelter, through houses and skyscrapers, to factories, underground bunkers and entire architectural compounds. A complete authored environment could serve as the physical map of a game.

The application must be game- and game-engine-agnostic, usable independently of any existing game project. It should be equally accessible to a human working in the desktop GUI and an AI agent or other external tool working through the CLI.

## Core goals

- Build upon BadBuilding's existing procedural building capabilities.
- Create new buildings from scratch, import real-world buildings or modify generated ones.
- Combine procedural generation with precise manual authoring in the same project.
- Produce visually convincing, detailed architecture rather than placeholder geometry.
- Support exterior, interior and underground architecture.
- Support individual structures and complete sites with multiple buildings.
- Provide a polished, pleasant and efficient desktop interface.
- Make architectural styles and reusable components extensible through external libraries.
- Export usable game assets without requiring a particular game or engine.
- Allow external tools and AI agents to create, inspect, modify and export projects through a CLI.

## 1. Creation workflows

All creation workflows should share the same editing tools and project capabilities.

### Handcrafted

- Start with an empty project and design buildings and structures freely.
- Draw custom footprints, walls, floor plans and architectural elements.
- Work with exact dimensions where desired.
- Create fictional locations without requiring geographic data.

### Procedural

- Generate complete buildings using BadBuilding and selected architectural styles.
- Control dimensions, floors, roofs, façade details, materials and interior generation.
- Generate deterministic variations using seeds.
- Retain the ability to edit the result rather than treating it as a finished, uneditable mesh.

### OSM-based

- Import actual building footprints and supported architectural features from OpenStreetMap.
- Generate architecture using the available geographic information.
- Manually reconstruct, improve or replace the generated result.

### Hybrid

- Mix handcrafted, imported and procedural structures in a single project.
- Generate a starting point, then modify any part of it manually.
- Regenerate selected elements without unnecessarily destroying handcrafted work.
- Reuse authored components in subsequent procedural generations.

## 2. Architectural geometry and authoring

Buildings must not be restricted to simple rectangular footprints, uniform floor stacks or vertically extruded boxes.

### Building forms

- Arbitrary, concave, irregular and asymmetric footprints.
- Straight, angled and curved walls.
- Independent footprints and dimensions for individual floors.
- Stepped, cascading and recessed façades.
- Overhangs, cantilevers, setbacks, terraces and balconies.
- Multiple building wings, towers and interconnected volumes.
- Courtyards, atriums and covered passages.
- Split levels, mezzanines and variable floor heights.
- Flat, pitched, curved and compound roofs, including multiple roof sections at different heights.
- Arches, vaults, columns, structural frames and other architectural forms.
- Foundations, raised platforms and below-ground levels.

### Assisted construction tools

- Footprint drawing and editing.
- Wall drawing, extension, splitting and connection.
- Extrusion, inset, offset, cutting, merging and duplication of architectural volumes.
- Floor duplication, repetition, mirroring and cascading tools.
- Profile-based and path-based geometry generation.
- Component arrays and distribution along straight or curved surfaces.
- Grid, vertex, edge and surface snapping.
- Measurements, alignment and precise dimensional controls.
- Manual geometry adjustments when procedural or parametric tools are insufficient.

Architectural relationships should remain meaningful during editing. For example, windows attached to a wall should respond sensibly when the wall is resized. Automated adjustments should remain under user control.

## 3. Façade authoring

- Dedicated façade and elevation editing tools.
- Manual and procedural placement of windows, doors, balconies and shopfronts.
- Repeating patterns, symmetry, floor-specific variations and custom façade sections.
- Recessed windows, bay windows, arches and irregular openings.
- Cornices, mouldings, decorative trims, columns and pilasters.
- Gutters, downpipes, ventilation, external air conditioning units and signage.
- Exterior stairs, fire escapes, railings and awnings.
- Editable architectural details with configurable dimensions and materials.
- Visual variation between floors, wings and different sides of a building.
- Weathered, damaged, renovated and abandoned appearances.

The application should support both clean modern architecture and older buildings with irregular additions, repairs and mixed architectural styles.

## 4. Interior authoring and generation

Interiors are an integral part of the application, not simply empty volumes inside exterior shells.

- Dedicated 2D floor plan editing and interactive 3D interior editing.
- Manual and procedural room subdivision.
- Interior walls, openings, doors, windows, floors and ceilings.
- Corridors, staircases, landings, elevators and service shafts.
- Variable room dimensions, ceiling heights and wall thicknesses.
- Room types, reusable layouts and interior presets.
- Manual furniture, fixture and prop placement.
- Optional procedural furnishing appropriate to the room's purpose and style.
- Interior materials, lighting placement and decorative details.
- Copying layouts between floors and buildings.
- Floor visibility controls, cutaway views and interior walkthroughs.

Interior detail should be selectable per building, floor or room. A building may be exterior-only, have a partially accessible interior, use fully procedural layouts or contain entirely handcrafted rooms. These approaches should coexist within one building.

## 5. Underground architecture

The ground floor must not be assumed to be the lowest possible level.

- Basements, bunkers, shelters and underground facilities.
- Negative floor levels and interconnected underground structures.
- Underground corridors, tunnels, stairways and sloped access ramps.
- Configurable wall, floor and ceiling thicknesses.
- Hatches, doors, shafts and service passages.
- Independent interior materials and lighting placement.
- Cutaway and sectional views suitable for editing below-ground geometry.

The studio authors the geometry of these structures. Terrain excavation, terrain openings and integration with surrounding landscapes are the responsibility of external tools or the consuming game.

## 6. Fences, walls and standalone structures

Fences and walls must be proper, visually convincing architectural assets, not generic placeholder meshes.

### Boundary authoring

- Straight, angled, curved and irregular boundary paths.
- Wooden fences, chain-link fences, metal railings, concrete panel fences, masonry walls and other styles.
- Detailed posts, panels, mesh patterns, pillars, foundations, caps and decorative elements appropriate to each style.
- Gates, wickets, openings and barriers.
- Automatic or manually adjusted post spacing, corner connections and segment alignment.
- Variable height, thickness, spacing and material assignments.
- Stepped and sloped sections with manually defined elevations.
- Rusted, damaged, crooked, repaired and weathered variants.
- Reusable fence and wall presets and external style libraries.

### Standalone structures and architectural assemblies

- Sheds, garages, kiosks, greenhouses, shelters and canopies.
- Guardhouses, watchtowers, loading platforms and industrial structures.
- Stairs, ramps, railings, platforms and covered walkways.
- Reusable structural frames, columns, beams and architectural modules.
- Other small or large man-made structures that do not necessarily qualify as buildings.

These elements should be usable independently, within buildings or as part of complete sites.

## 7. Site and compound authoring

A project may contain multiple buildings, structures and surrounding architectural elements. The user should be able to create a complete factory, residential property, Polish działka, railway facility, military compound or handcrafted neighbourhood.

- Placement, duplication, grouping, alignment and organization of multiple structures.
- Property boundaries, fences, walls and entrances.
- Architectural ground surfaces such as concrete slabs, paving, courtyards, parking areas and driveways.
- Raised foundations, loading yards, platforms, steps and ramps.
- Placement of imported or library-based props, street furniture, utility fixtures and decorative assets.
- Support for separately authored and reusable subassemblies.
- Independent editing and export of individual elements, buildings or the entire site.

Ground surfaces in this context are authored architectural geometry. Terrain generation, terrain sculpting, landscape painting and large-scale world generation are outside the current scope.

## 8. Architectural style and component libraries

Architectural styles must live in external, extensible libraries rather than being hardcoded into the application. New libraries should be easy to add, share and update as new architectural styles are discovered, ideally without recompiling the application.

A style library may contain:

- Architectural rules, proportions and generation presets.
- Characteristic footprints, roof forms and façade arrangements.
- Windows, doors, balconies, pillars, ornaments and trims.
- Structural components and reusable assemblies.
- Interior layouts, room presets and furnishing rules.
- Materials, textures and weathering presets.
- Fence, wall and gate designs.
- Building templates and example structures.

Example styles include Polish PRL architecture, historical European townhouses, brutalism, industrial architecture, modern commercial buildings, American suburban houses, Scandinavian timber architecture, medieval structures and fictional or futuristic styles. These are examples, not a fixed list or a requirement to ship every style initially.

Styles should assist authoring rather than impose rigid geometric limitations. The user must be able to override individual style rules, mix styles within a single building, and create custom components without depending on an existing style.

General-purpose component, material and prop libraries should also be reusable independently of any particular architectural style.

### Style authoring

- Browse, import and manage installed libraries.
- Create and edit styles and reusable components within the application.
- Preview style components and generated building variations.
- Create new styles from existing libraries and authored architecture.
- Make library contents available to both the GUI and CLI.
- Keep existing projects usable when libraries are updated or unavailable, with clear reporting of missing dependencies.

## 9. Materials and texturing

An integrated texturing and material workflow should allow users to finish architecture without constantly switching to another application.

- PBR materials and texture sets.
- Per-element and per-surface material assignment.
- Material presets and reusable libraries.
- Automatic UV mapping and editable UV scale, orientation and offset.
- Consistent texture alignment across repeated architectural elements.
- Tiling materials, triplanar mapping where appropriate, and texture atlases.
- Texture painting, material blending and vertex colour editing where supported.
- Decal placement for signage, stains, cracks, graffiti and other details.
- Procedural dirt, moss, rust, wear and colour variation.
- Emissive materials for illuminated windows and signs.
- Independent interior and exterior finishes.
- Import and use external textures and materials.

The same structure should be able to represent a pristine, aged, renovated or abandoned building without needing to be rebuilt from scratch.

## 10. OpenStreetMap support

OSM is a first-class source of architectural and geographic information, but it is never mandatory for creating a project.

- Import local OSM datasets and support retrieving geographic data online.
- Interactive map-based selection of individual buildings, properties and larger areas.
- Import building footprints, building parts, multipolygons and courtyard openings.
- Use available tags for dimensions, floor counts, roof shapes, building types and other relevant attributes.
- Import supported fences, walls, gates, boundaries and other architectural features when present in the source data.
- Preserve source identifiers, source metadata, geographic coordinates, orientation and scale.
- Handle incomplete or inconsistent data with configurable defaults and procedural assistance.
- Assign architectural styles automatically using configurable rules, with manual overrides.
- Support local editing coordinates while retaining geographic placement information where applicable.
- Allow footprint editing, replacement architecture and additional handcrafted structures not present in OSM.
- Preserve authored changes across source-data refreshes where the original features can be matched; expose conflicts rather than silently discarding work.
- Support reference photographs and other user-provided imagery for reconstructing actual façades and details.
- Retain applicable source attribution and licensing information for imported data and exported outputs.

OSM data provides the geographic foundation and available attributes. It does not generally contain sufficient architectural or interior detail to reconstruct a building accurately without additional information or manual authoring.

## 11. Editing quality of life

- Non-destructive editing wherever practical, with undo and redo.
- Clear project, building, floor, room and component hierarchies.
- Multi-selection, grouping, copy and paste, duplication and reusable templates.
- Isolation, locking and visibility controls for individual elements and floors.
- Perspective, orthographic, top-down and elevation views.
- Section and cutaway views.
- Optional split views for 2D plans and 3D architecture.
- Reference image and floor plan overlays with scale and alignment controls.
- Searchable component, style, material and asset browsers with previews.
- Context-sensitive tools and properties.
- Customizable keyboard shortcuts, snapping and units.
- Project save/load, autosave and recovery.
- Clear validation feedback for invalid geometry, missing assets and export problems.
- First-person walkthrough and real-time visual previews of materials, lighting and interiors.

## 12. Desktop application and interface

A standalone C# desktop application with a modern, polished and responsive interface. It must not require launching a game or game editor to author architecture.

The interface should prioritize a large working viewport, compact panels, legible typography, consistent icons, keyboard efficiency and discoverable tools. Dockable panels and customizable layouts are desirable. An Everforest-inspired theme would suit the visual direction, with theme customization where practical.

The interface should provide convenient access to architecture, façades, floor plans, interiors, structures, site composition, materials, library management and export. The exact workspace and panel arrangement is left open.

The goal is an enjoyable specialist authoring application, not a general-purpose modelling suite or a collection of developer test controls.

## 13. CLI and AI-assisted authoring

The CLI is a first-class interface, not an afterthought. Sage and other agents or external tools should be able to work with the same projects and libraries as the desktop GUI without needing to simulate mouse clicks.

- Headless project creation, loading, saving and inspection.
- OSM import and geographic feature queries.
- Building, structure and complete site generation.
- Manual architectural operations through commands or structured inputs.
- Editing footprints, floors, walls, roofs, façades, rooms, boundaries and materials.
- Style and component library discovery, creation, modification and validation.
- Deterministic generation and batch operations.
- Machine-readable project inspection, command output and diagnostics.
- Automated validation, visual preview generation and asset export.
- Clear documentation and discoverable command options.
- Meaningful error messages and exit codes.

GUI and CLI editing should preserve the same project information. An AI agent can generate a building or compound, the user can refine it in the GUI, and the agent can continue editing the refined project without losing manual changes.

Use a documented, accessible project representation suitable for automation and external integration. The exact CLI syntax, serialization and internal implementation are not prescribed here.

## 14. Game-ready output and interoperability

The studio should create assets that can be consumed by different game engines, games and asset pipelines. No particular engine should be required for the core authoring workflow.

- Export individual components, structures, buildings, interiors or entire sites.
- Support common 3D interchange formats, including GLB/glTF and other formats where practical.
- Preserve scale, orientation, materials, UVs and texture references.
- Support separate or combined geometry, depending on the intended use.
- Provide configurable mesh detail and optimization options.
- Generate or export LODs, collision geometry and lightmap UVs where appropriate.
- Preserve meaningful object hierarchy and reusable instances where supported.
- Optionally include semantic metadata for doors, windows, floors, rooms, lights and other functional elements.
- Support navigation and occlusion-related geometry or metadata where useful without depending on a specific engine's runtime systems.
- Export geographic placement and source feature associations when available.
- Support portable, documented export profiles and optional downstream integrations.

A complete environment should be usable as the architectural foundation of a playable level. Gameplay, AI, physics behavior, interactive-object implementation and engine-specific runtime systems remain the responsibility of the consuming game or engine.

## 15. BadBuilding compatibility and replacement workflow

The application is intended to build on BadBuilding, not to discard its existing procedural capabilities.

An important use case is replacing an unsatisfactory procedurally generated real-world building with an authored version. For example, a user could identify a generated building in a geographically based driving game, bring the corresponding building definition or footprint into the studio, redesign it and export the improved version for use in place of the original.

Desired capabilities:

- Reuse BadBuilding generation capabilities and existing useful libraries where feasible.
- Import and modify generated building definitions, preserving editability wherever possible.
- Export authored architecture and sufficient metadata for external consumers to identify and place a replacement.
- Preserve source feature associations and geographic transforms for OSM-derived projects.
- Support manually created replacements as well as edited procedural buildings.
- Keep handcrafted replacements distinct from automatically generated content so they can be retained during downstream regeneration, where the consuming system supports overrides.
- Support reuse of authored components and style improvements in future procedural generation.

Baltic Drive is one example of a potential consumer, not a dependency, architectural constraint or required integration target for the studio itself. No assumptions are made here about the current code, data formats, asset loading, world streaming or replacement mechanisms of Baltic Drive or any other game. The existing BadBuilding code and consumer-specific integration requirements must be assessed separately.

## 15a. Tecton as the generator games run (Tom, 16 December 2026)

*Added after the concept above was written. Where it and section 15 disagree, this wins.*

Games will use Tecton the way Baltic Drive uses BadBuilding today: as the library they call to generate their
buildings, not only as a studio whose exports they load. Baltic Drive generates all of Poland this way, over 17
million buildings, so this is the scale Tecton has to work at. Tecton is to be the better tool for it:

- More architectural styles, and a style library that keeps growing.
- Interiors for all of them, not only the styles BadBuilding furnishes today.
- Buildings made from scratch, as well as generated ones.
- Facades, texturing, stairwells, entrances and the other parts a style is made of, designed in the studio.
- Other uses built on the same foundation as they come up.

Section 15 calls Baltic Drive "one example of a potential consumer, not a dependency". That still holds for the studio:
it must work without any game. But being a game's generator, at Baltic Drive's scale, is now a requirement, not an
option. What follows from that:

- **A library, not only an app.** The generator (Tecton.Core and Tecton.Procedural today) stays free of the desktop
  app and its UI, so a game references it the way it references BadBuilding.
- **The same building every time.** The same inputs give the same building, in the game or in the studio, on any
  machine, so a building looked at in the studio is the one the game will make.
- **Millions, not dozens.** Generating has to be fast and light enough for a whole country, streamed as the player
  moves, with interiors made only when they're needed.
- **The studio feeds the game.** Styles, components and buildings authored in the studio are what the game's
  generation uses: a style improved in Tecton improves every building of that style in the game, and a hand-made
  building replaces its generated one (section 15's replacements).
- **A way across.** A game using BadBuilding today should be able to move to Tecton without rebuilding its world.

Baltic Drive runs on .NET 8 and will be ported to .NET 10 (Tom, 16 December 2026), so Tecton's generator can target
.NET 10 like the rest of Tecton. Still open, for Tom (and Noor, who knows the game): which of BadBuilding's calls
Baltic Drive uses and how it streams buildings, and how authored styles and buildings should reach a game (compiled
in, or data files it reads). Reading Baltic Drive's code would answer the first; that repository isn't one Tecton's
sessions can see yet.

## 16. Scope boundaries

### In scope

Architectural design, procedural generation, manual and hybrid authoring, interiors, underground structures, fences, walls, man-made site geometry, external style libraries, texturing, OSM support, AI-friendly CLI access and engine-independent game asset export.

### Outside the current scope

- Terrain generation, terrain editing and large-scale landscape authoring.
- General-purpose world simulation and gameplay systems.
- Traffic simulation, NPC behavior, quests and game logic.
- Replacing a general-purpose 3D modelling suite or game engine.
- Requiring direct integration with any specific game for normal operation.

Existing capabilities should be evaluated before selecting implementation details. This document describes the desired product and feature set, not a prescribed architecture, technical implementation plan, release schedule or commitment to deliver every feature in an initial version.

## Overall vision

One application for the human-built environment, from the smallest shed to the tallest skyscraper and the deepest bunker.

Generate when speed matters. Author manually when precision matters. Combine both whenever useful. Import real geography or work entirely from imagination. Create reusable architectural styles and components that make future projects easier. Work through a beautiful desktop interface or let an AI agent do the same work through the CLI.

The result should belong to the author, not to any particular game or engine.
