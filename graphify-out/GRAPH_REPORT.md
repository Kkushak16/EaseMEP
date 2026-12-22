# Graph Report - EaseMEP  (2026-12-23)

## Corpus Check
- 142 files · ~385,454 words
- Verdict: corpus is large enough that graph structure adds value.

## Summary
- 1883 nodes · 3950 edges · 102 communities (98 shown, 4 thin omitted)
- Extraction: 86% EXTRACTED · 14% INFERRED · 0% AMBIGUOUS · INFERRED: 572 edges (avg confidence: 0.83)
- Token cost: 0 input · 0 output

## Graph Freshness
- Built from commit: `b6a5b665`
- Run `git rev-parse HEAD` and compare to check if the graph is stale.
- Run `graphify update .` after code changes (no API cost).

## Community Hubs (Navigation)
- SparseGrid
- SmartMepRouter.Core.Geometry
- MainViewModel
- Design — Smart MEP Router
- SmartMepRouter.Revit.csproj
- Window
- RunMetrics
- RouteResult
- ConnectorInfo
- MinHeap
- Architecture — Smart MEP Router
- SpatialHash3D
- Aabb
- SceneDto
- ExtractionOptions
- UserSettings
- RoutingController
- Phases — Smart MEP Router
- PRD — Smart MEP Router
- Router
- EaseMEP — Smart MEP Router for Autodesk Revit
- 🛠️ EaseMEP — Installation & Working Guide
- FailureReasonCode
- IExternalCommand
- .BuildRouteObstacles
- SpaceMetrics
- .CreateObstacleFromElement
- DuctCreationOptions
- MainView
- .VisualizeObstacles
- SleeveService
- CollisionVerificationResult
- Memory — Smart MEP Router
- .Verify
- CostModel
- .TransformOutline
- .Place
- Rules — Smart MEP Router
- Direction3D
- ExtractionResult
- .Extract
- .CreatePipeRoute
- Smart MEP Router — Master
- SelfTestApp
- DuctCreationResult
- RevitActionHandler
- App
- PickedConnector
- Tokens.Light.xaml
- SmartMepRouter.Revit.Creation
- .Solve
- .Show
- DuctSpec
- RoutingController.cs
- .ConnectOne
- README.md
- ObbObstacle
- CostZoneAndHydraulicsTests
- EaseMEP — Investor & Customer Pitch Notes
- Tokens.Dark.xaml
- PipeSpec
- Vec3
- .BlockObstacleDirectional
- StructureIndex
- .RunLight
- .ResolveLevel
- PipeCreationOptions
- .CreateCableTrayRoute
- CableTrayCreationOptions
- 🎬 3. Three-Minute Demonstration Video Script
- .Apply
- SmartMepRouter.Core.Connectors
- .Execute
- RouteSettings
- AuditRegressionTests
- .Execute
- .RoutePlainAStar
- MepDiscipline
- BatchRouteRequest
- UiSmokeTests
- .Assemble
- BatchRouteItemResult
- RouteOutcome
- PreparedRoute
- SceneLoader
- SceneDefinition
- .RouteAll_CrossingPairs_SecondRouteAvoidsFirst
- .PipeRoute_3DRoutingAroundObstacles_SolvesWithZeroCollisions
- SettingsStore
- ObstacleDto
- 🎯 Step-by-Step Working Guide
- .CreateDuctRoute
- IObstacle
- .Execute
- .Execute
- 🛠️ Installation Guide
- DuctDto
- PlainNodeComparer
- .Extract

## God Nodes (most connected - your core abstractions)
1. `Vec3` - 175 edges
2. `Aabb` - 97 edges
3. `SparseGrid` - 85 edges
4. `SmartMepRouter.Core.Geometry` - 65 edges
5. `Router` - 61 edges
6. `MainViewModel` - 60 edges
7. `BoxObstacle` - 48 edges
8. `Direction3D` - 45 edges
9. `Window` - 45 edges
10. `SmartMepRouter.Core.Spatial` - 44 edges

## Surprising Connections (you probably didn't know these)
- `BatchRouterTests` --references--> `Aabb`  [EXTRACTED]
  tests/SmartMepRouter.Core.Tests/BatchRouterTests.cs → src/SmartMepRouter.Core/Geometry/Aabb.cs
- `CostZoneAndHydraulicsTests` --references--> `Aabb`  [EXTRACTED]
  tests/SmartMepRouter.Core.Tests/CostZoneAndHydraulicsTests.cs → src/SmartMepRouter.Core/Geometry/Aabb.cs
- `FabricationConstraintsTests` --references--> `Aabb`  [EXTRACTED]
  tests/SmartMepRouter.Core.Tests/FabricationConstraintsTests.cs → src/SmartMepRouter.Core/Geometry/Aabb.cs
- `RouterTests` --references--> `Aabb`  [EXTRACTED]
  tests/SmartMepRouter.Core.Tests/RouterTests.cs → src/SmartMepRouter.Core/Geometry/Aabb.cs
- `Window` --references--> `MainViewModel`  [INFERRED]
  src/SmartMepRouter.UI/Views/MainView.xaml → src/SmartMepRouter.UI/ViewModels/MainViewModel.cs

## Import Cycles
- None detected.

## Communities (102 total, 4 thin omitted)

### Community 0 - "SparseGrid"
Cohesion: 0.08
Nodes (26): IEquatable, NodeRecord, CancellationToken, IReadOnlyList, NodeStore, GridCell, X, Y (+18 more)

### Community 1 - "SmartMepRouter.Core.Geometry"
Cohesion: 0.10
Nodes (10): SmartMepRouter.Core.Metrics, SmartMepRouter.Core.Tests, SmartMepRouter.Bench, SmartMepRouter.Core.Post, SmartMepRouter.Core.Scenes, SmartMepRouter.Core.Geometry, SmartMepRouter.Core.Search, SmartMepRouter.Core.Diagnostics (+2 more)

### Community 2 - "MainViewModel"
Cohesion: 0.05
Nodes (43): INotifyPropertyChanged, MainViewModel, Allow45DegreeBends, Banner, CanGenerate, CanPick, CanPreview, ClearanceError (+35 more)

### Community 3 - "Design — Smart MEP Router"
Cohesion: 0.08
Nodes (26): 10. Figma setup (optional, for the portfolio case study), 11. What not to do, 1. What the reference design is doing, 2. Window frame, 3.1 Dark, 3.2 Light, 3.3 Contrast notes, 3.4 Mapping from the reference light palette (+18 more)

### Community 4 - "SmartMepRouter.Revit.csproj"
Cohesion: 0.07
Nodes (27): net8.0, coverlet.collector (6.0.0), Microsoft.NET.Test.Sdk (17.8.0), System.Text.Json (8.0.5), xunit (2.6.5), xunit.runner.visualstudio (2.5.6), netstandard2.0, Microsoft.NET.Sdk (+19 more)

### Community 5 - "Window"
Cohesion: 0.05
Nodes (38): Banner, CanGenerate, CanPreview, ClearanceError, ClearanceMarginMm, EndConnectorText, EndpointError, GenerateButtonText (+30 more)

### Community 6 - "RunMetrics"
Cohesion: 0.07
Nodes (26): DateTime, ITestOutputHelper, JsonSerializerOptions, MetricsWriter, RunMetrics, Algorithm, BendCount, BlockedCells (+18 more)

### Community 7 - "RouteResult"
Cohesion: 0.09
Nodes (24): FailureReport, IReadOnlyList, RouteResult, BendCount, BlockingElementIds, FailureReport, IsSuccess, LengthFeet (+16 more)

### Community 8 - "ConnectorInfo"
Cohesion: 0.05
Nodes (37): ConnectorSet, Domain, ISelectionFilter, ConnectorInfo, DiameterFeet, Direction, Discipline, HeightFeet (+29 more)

### Community 9 - "MinHeap"
Cohesion: 0.23
Nodes (7): InvalidOperationException, IComparer, MinHeap, Capacity, Count, Fact, MinHeapTests

### Community 10 - "Architecture — Smart MEP Router"
Cohesion: 0.12
Nodes (17): 10. Preview, 11. Threading and events, 12. Settings and logging, 13. Error taxonomy, 14. Build and versioning, 15. Testing, 16. Performance notes, 1. Principles (+9 more)

### Community 11 - "SpatialHash3D"
Cohesion: 0.16
Nodes (10): Dictionary, ISet, List, SpatialHash3D, BucketCount, CellSize, ItemCount, SpatialKey (+2 more)

### Community 12 - "Aabb"
Cohesion: 0.13
Nodes (9): Aabb, Center, Extents, Max, Min, Size, Volume, Fact (+1 more)

### Community 13 - "SceneDto"
Cohesion: 0.14
Nodes (15): List, BoundsDto, Max, Min, EndpointDto, Dir, Pos, SceneDto (+7 more)

### Community 14 - "ExtractionOptions"
Cohesion: 0.08
Nodes (25): ElementId, ISet, ExtractionOptions, ClearanceFeet, CorridorMarginFeet, DiameterFeet, DuctHeightFeet, DuctWidthFeet (+17 more)

### Community 15 - "UserSettings"
Cohesion: 0.10
Nodes (19): OnDeserializing, UserSettings, Allow45DegreeBends, ClearanceMarginMm, Discipline, IncludeCeilings, IncludeColumns, IncludeExistingMep (+11 more)

### Community 16 - "RoutingController"
Cohesion: 0.21
Nodes (8): CancellationTokenSource, ExternalEvent, Action, Document, IReadOnlyList, UIApplication, RoutingController, Task

### Community 17 - "Phases — Smart MEP Router"
Cohesion: 0.12
Nodes (16): Backlog (v1.2 and v2), Dependency overview, Phase 0 — Environment and skeleton (about 1 week), Phase 10 — Packaging and demo (about 1 week), Phase 11 — 45° Bends and Diagonal Offsets (about 2 weeks), Phase 12 — Multi-Discipline MEP: Pipes & Cable Trays (v1.1), Phase 1 — Core router, offline (about 2 weeks), Phase 2 — Obstacles, scenes, benchmark harness (about 2 weeks) (+8 more)

### Community 18 - "PRD — Smart MEP Router"
Cohesion: 0.14
Nodes (14): 10. Competitive and research context, 11. Risks, 12. Assumptions, 13. Acceptance criteria for v1, 1. Summary, 2. Problem, 3. Users, 4. Goals and non-goals (+6 more)

### Community 19 - "Router"
Cohesion: 0.20
Nodes (11): CancellationToken, IReadOnlyList, CorridorWideningRouter, Router, ZoneRange, BoxObstacle, Bounds, Id (+3 more)

### Community 20 - "EaseMEP — Smart MEP Router for Autodesk Revit"
Cohesion: 0.17
Nodes (12): 📊 Benchmark Scoreboard, 📖 Documentation & Guides, EaseMEP — Smart MEP Router for Autodesk Revit, In-Revit integration test, ✨ Key Features, 📜 License & Compliance, 🚀 Overview, 🎬 Product Demo (+4 more)

### Community 21 - "🛠️ EaseMEP — Installation & Working Guide"
Cohesion: 0.08
Nodes (24): 1. System Requirements & Prerequisites, 2. Installation Guide, 3. First Launch & Ribbon Verification, 4. Step-by-Step Working Guide, 5. Multi-Discipline Support, 6. Failure Diagnostics & Obstacle Pinpointing, 7. Troubleshooting & FAQ, 🛠️ EaseMEP — Installation & Working Guide (+16 more)

### Community 22 - "FailureReasonCode"
Cohesion: 0.07
Nodes (28): FailureReasonCode, Cancelled, CollisionCheckFailed, ConnectorMismatch, CorridorLimitReached, EndBlocked, EndStubBlocked, FittingFeasibilityFailed (+20 more)

### Community 23 - "IExternalCommand"
Cohesion: 0.09
Nodes (19): IExternalCommand, BuiltInCategory, ElementSet, ExternalCommandData, MEPCurve, Result, AutoHangersCommand, BuiltInCategory (+11 more)

### Community 24 - ".BuildRouteObstacles"
Cohesion: 0.36
Nodes (4): CancellationToken, IReadOnlyList, List, BatchRouter

### Community 25 - "SpaceMetrics"
Cohesion: 0.17
Nodes (11): SpaceMetrics, IEnumerable, SpaceMetrics, AabbVolumeCuFt, AverageOverApproximationRatio, ExactVolumeCuFt, ObstacleCount, RotatedObstacleCount (+3 more)

### Community 26 - ".CreateObstacleFromElement"
Cohesion: 0.20
Nodes (10): FamilyInstance, Options, BoundingBoxXYZ, Element, GeometryElement, List, Solid, Transform (+2 more)

### Community 27 - "DuctCreationOptions"
Cohesion: 0.11
Nodes (17): ConnectorShape, Other, Oval, Rectangular, Round, Connector, ElementId, DuctCreationOptions (+9 more)

### Community 28 - "MainView"
Cohesion: 0.22
Nodes (7): CanPick, RoutedEventArgs, PickEndButton, PickStartButton, MainView, ViewModel, Button

### Community 29 - ".VisualizeObstacles"
Cohesion: 0.36
Nodes (7): Curve, Document, ElementId, IReadOnlyList, List, XYZ, ObstacleVisualizer

### Community 30 - "SleeveService"
Cohesion: 0.09
Nodes (32): CurveLoop, Floor, Penetration, Profile, BoundingBoxXYZ, BuiltInCategory, BuiltInParameter, DirectShape (+24 more)

### Community 31 - "CollisionVerificationResult"
Cohesion: 0.33
Nodes (5): List, CollisionVerificationResult, CollidingObstacleIds, Details, HasCollisions

### Community 32 - "Memory — Smart MEP Router"
Cohesion: 0.18
Nodes (10): 1. Current state, 2. Environment, 3. Decisions, 4. Known pitfalls and corrections to earlier notes, 5. Verified resources (opened during search), 6. Unverified leads (check before use), 7. Open questions, 8. Session log (+2 more)

### Community 33 - ".Verify"
Cohesion: 0.20
Nodes (5): IEnumerable, IReadOnlyList, CollisionVerifier, Fact, FortyFiveDegreeRoutingTests

### Community 34 - "CostModel"
Cohesion: 0.09
Nodes (20): List, CostModel, Allow45DegreeBends, CostZones, Default, EndStubCells, EndStubLengthFeet, FewerBends (+12 more)

### Community 35 - ".TransformOutline"
Cohesion: 0.38
Nodes (4): Outline, Transform, XYZ, SearchCorridorBuilder

### Community 36 - ".Place"
Cohesion: 0.06
Nodes (38): Section, Document, ElementSet, ExternalCommandData, Result, KeepOutZoneCommand, BoundingBoxXYZ, BuiltInParameter (+30 more)

### Community 37 - "Rules — Smart MEP Router"
Cohesion: 0.20
Nodes (9): A. Architecture rules, B. Coding rules (C#), C. Verification rules (anti-hallucination), D. Testing rules, E. Git and workflow, F. UI rules, G. Definition of done (per task), H. Instructions for AI assistants (+1 more)

### Community 38 - "Direction3D"
Cohesion: 0.06
Nodes (32): dx, dy, dz, f1, f2, Direction3D, NegativeX, NegativeY (+24 more)

### Community 39 - "ExtractionResult"
Cohesion: 0.20
Nodes (10): IReadOnlyList, ExtractionResult, CorridorBounds, Duration, HostObstacleCount, LinkObstacleCount, Obstacles, TotalObstacleCount (+2 more)

### Community 40 - ".Extract"
Cohesion: 0.16
Nodes (10): ICollection, BuiltInCategory, Document, List, Outline, Document, List, Outline (+2 more)

### Community 41 - ".CreatePipeRoute"
Cohesion: 0.22
Nodes (9): PipeType, Document, IReadOnlyList, Connector, Document, ElementId, MEPSystemClassification, PipingSystemType (+1 more)

### Community 42 - "Smart MEP Router — Master"
Cohesion: 0.22
Nodes (8): 1. One-line summary, 2. Status, 3. Document map, 4. Scope, 5. Glossary, 6. Open questions, 7. How to start every work session, Smart MEP Router — Master

### Community 43 - "SelfTestApp"
Cohesion: 0.10
Nodes (30): Application, ApplicationInitializedEventArgs, FloorType, HangerOptions, EndOffsetMm, IncludeLinks, MaxRodMm, SpacingOverrideMm (+22 more)

### Community 44 - "DuctCreationResult"
Cohesion: 0.19
Nodes (11): ElementId, IReadOnlyList, DuctCreationResult, DuctIds, ErrorDescriptions, ErrorMessage, FailingElementIds, FittingIds (+3 more)

### Community 45 - "RevitActionHandler"
Cohesion: 0.31
Nodes (5): ConcurrentQueue, IExternalEventHandler, Action, UIApplication, RevitActionHandler

### Community 46 - "App"
Cohesion: 0.16
Nodes (10): BitmapSource, SmartMepRouter.Revit, IExternalApplication, RibbonPanel, Color, Result, UIControlledApplication, App (+2 more)

### Community 47 - "PickedConnector"
Cohesion: 0.19
Nodes (11): ElementId, XYZ, PickedConnector, ConnectorId, Info, IsFreePoint, Label, OwnerId (+3 more)

### Community 49 - "SmartMepRouter.Revit.Creation"
Cohesion: 0.08
Nodes (11): SmartMepRouter.Revit.Services, SmartMepRouter.RevitSelfTest, SmartMepRouter.Revit.Controller, SmartMepRouter.Revit.Commands, SmartMepRouter.Revit.Extraction, SmartMepRouter.Revit.Creation, Units, CableTrayBuilder (+3 more)

### Community 50 - ".Solve"
Cohesion: 0.15
Nodes (11): IReadOnlyList, FittingFeasibility, FittingFeasibilityResult, IsFeasible, ShortestSegmentLengthFeet, Violations, CorridorWideningOptions, EnableWideningOnNoPath (+3 more)

### Community 51 - ".Show"
Cohesion: 0.43
Nodes (4): Document, ElementId, IReadOnlyList, RoutePreviewDrawer

### Community 52 - "DuctSpec"
Cohesion: 0.18
Nodes (10): DuctSpec, ClearanceAndInsulationFeet, ClearanceFeet, DiameterFeet, HeightFeet, InsulationFeet, IsRound, Shape (+2 more)

### Community 53 - "RoutingController.cs"
Cohesion: 0.20
Nodes (4): SmartMepRouter.UI.Settings, SmartMepRouter.UI.ViewModels, SmartMepRouter.UI.Views, SmartMepRouter.Revit.Preview

### Community 54 - ".ConnectOne"
Cohesion: 0.08
Nodes (33): FailureProcessingResult, FailuresAccessor, IFailuresPreprocessor, ElementId, List, RoutingFailuresPreprocessor, DismissedWarnings, ErrorDescriptions (+25 more)

### Community 55 - "README.md"
Cohesion: 0.17
Nodes (6): 1-Click Install, ⚡ 1. Rapid Installation (Under 60 Seconds), 🏢 2. Sample Model Preparation, 🔍 4. Verification Checklist, EaseMEP — Demo Walkthrough & Video Script Guide, Prerequisites

### Community 56 - "ObbObstacle"
Cohesion: 0.20
Nodes (8): ObbObstacle, AxisX, AxisY, AxisZ, Bounds, Center, HalfExtents, Id

### Community 57 - "CostZoneAndHydraulicsTests"
Cohesion: 0.08
Nodes (26): ArgumentOutOfRangeException, SmartMepRouter.Core.Sizing, CostZone, Bounds, Name, PenaltyPerFoot, IReadOnlyList, Fluid (+18 more)

### Community 58 - "EaseMEP — Investor & Customer Pitch Notes"
Cohesion: 0.17
Nodes (11): 1. In-Search Fabrication Enforcement (FR-16, FR-18), 2. 15-Axis SAT Oriented Bounding Boxes (FR-04), 3. Linked Model Coordinate Awareness (FR-05), 4. Anisotropic Travel-Axis Inflation (FR-17), 5. Atomic Rollback & Error Transparency (FR-11, FR-13), 🚀 Commercial Readiness, EaseMEP — Investor & Customer Pitch Notes, 🎯 Executive Summary (+3 more)

### Community 60 - "PipeSpec"
Cohesion: 0.29
Nodes (6): PipeSpec, ClearanceAndInsulationFeet, ClearanceFeet, DiameterFeet, InsulationFeet, TotalInflationFeet

### Community 61 - "Vec3"
Cohesion: 0.09
Nodes (17): Vec3, X, Y, Z, IReadOnlyList, List, EndpointAligner, IReadOnlyList (+9 more)

### Community 63 - ".BlockObstacleDirectional"
Cohesion: 0.21
Nodes (4): IReadOnlyList, RealWorldScenarios, Fact, EvaluationAndAblationTests

### Community 65 - "StructureIndex"
Cohesion: 0.13
Nodes (18): Entry, Entry, OpenList, Count, BoundingBoxXYZ, BuiltInCategory, Dictionary, Document (+10 more)

### Community 66 - ".RunLight"
Cohesion: 0.18
Nodes (15): Candidate, Duct, FillPatternElement, OverrideGraphicSettings, BoundingBoxXYZ, Color, Connector, Document (+7 more)

### Community 67 - ".ResolveLevel"
Cohesion: 0.28
Nodes (8): DuctType, Connector, Document, ElementId, Level, MechanicalSystemType, MEPSystemClassification, DuctSystemResolver

### Community 68 - "PipeCreationOptions"
Cohesion: 0.20
Nodes (10): Connector, ElementId, PipeCreationOptions, DiameterFeet, EndTerminalConnector, LevelId, PipeTypeId, Slope (+2 more)

### Community 69 - ".CreateCableTrayRoute"
Cohesion: 0.24
Nodes (7): CableTrayType, Document, IReadOnlyList, Connector, Document, ElementId, CableTraySystemResolver

### Community 70 - "CableTrayCreationOptions"
Cohesion: 0.22
Nodes (9): Connector, ElementId, CableTrayCreationOptions, CableTrayTypeId, EndTerminalConnector, HeightFeet, LevelId, StartTerminalConnector (+1 more)

### Community 71 - "🎬 3. Three-Minute Demonstration Video Script"
Cohesion: 0.29
Nodes (7): 🎬 3. Three-Minute Demonstration Video Script, Segment 1: Introduction & Non-Modal UI (`0:00 – 0:30`), Segment 2: Interactive Connector Selection (`0:30 – 1:15`), Segment 3: Non-Destructive DirectShape Preview (`1:15 – 1:45`), Segment 4: Fabrication Constraints & Optimization Presets (`1:45 – 2:15`), Segment 5: Native Duct & Fitting Generation (`2:15 – 2:45`), Segment 6: Atomic Rollback & Undo Guarantee (`2:45 – 3:00`)

### Community 72 - ".Apply"
Cohesion: 0.22
Nodes (11): IReadOnlyList, List, SlopeResult, Error, Points, RequiredFallFeet, Success, SlopeShaper (+3 more)

### Community 73 - "SmartMepRouter.Core.Connectors"
Cohesion: 0.20
Nodes (6): SmartMepRouter.Core.Connectors, CableTraySpec, ClearanceFeet, HeightFeet, TotalInflationFeet, WidthFeet

### Community 74 - ".Execute"
Cohesion: 0.18
Nodes (12): BuiltInCategory, Document, ElementSet, ExternalCommandData, HashSet, IEnumerable, List, MEPCurve (+4 more)

### Community 75 - "RouteSettings"
Cohesion: 0.12
Nodes (15): RouteSettings, Allow45DegreeBends, ClearanceMm, Discipline, IncludeCeilings, IncludeColumns, IncludeExistingMep, IncludeFraming (+7 more)

### Community 76 - "AuditRegressionTests"
Cohesion: 0.24
Nodes (3): Fact, IReadOnlyList, AuditRegressionTests

### Community 77 - ".Execute"
Cohesion: 0.16
Nodes (10): ElementSet, ExternalCommandData, Result, BatchRouteCommand, IEnumerable, UIDocument, CommandHelpers, ElementSet (+2 more)

### Community 78 - ".RoutePlainAStar"
Cohesion: 0.22
Nodes (8): BaselineRouter, PlainNode, Cell, F, G, Seq, IReadOnlyList, Program

### Community 79 - "MepDiscipline"
Cohesion: 0.33
Nodes (4): MepDiscipline, CableTray, Duct, Pipe

### Community 80 - "BatchRouteRequest"
Cohesion: 0.13
Nodes (15): BatchRouteRequest, CellSizeFeet, ClearanceAndInsulationFeet, CorridorBounds, DistanceFeet, DuctHeightFeet, DuctWidthFeet, EnableDirectional (+7 more)

### Community 81 - "UiSmokeTests"
Cohesion: 0.19
Nodes (7): ComboBox, DependencyObject, Exception, Action, Fact, IEnumerable, UiSmokeTests

### Community 82 - ".Assemble"
Cohesion: 0.27
Nodes (9): SegmentFactory, Connector, Document, IEnumerable, IReadOnlyList, List, MEPCurve, XYZ (+1 more)

### Community 83 - "BatchRouteItemResult"
Cohesion: 0.17
Nodes (12): BatchRouteItemResult, Id, Order, RequestIndex, ReservedObstacles, Result, BatchRouteResult, AllSucceeded (+4 more)

### Community 84 - "RouteOutcome"
Cohesion: 0.18
Nodes (10): ElementId, IEnumerable, IReadOnlyList, List, RouteOutcome, BlockingElementIds, Messages, Path (+2 more)

### Community 85 - "PreparedRoute"
Cohesion: 0.18
Nodes (11): PreparedRoute, DiameterFeet, End, Extraction, HeightFeet, RawObstacles, Settings, Shape (+3 more)

### Community 87 - "SceneDefinition"
Cohesion: 0.20
Nodes (10): List, SceneDefinition, CorridorBounds, Duct, EndDir, EndPos, Id, Obstacles (+2 more)

### Community 88 - ".RouteAll_CrossingPairs_SecondRouteAvoidsFirst"
Cohesion: 0.36
Nodes (4): Fact, InlineData, Theory, BatchRouterTests

### Community 90 - "SettingsStore"
Cohesion: 0.32
Nodes (4): CancelEventArgs, SettingsStore, Fact, CancellationAndSettingsTests

### Community 91 - "ObstacleDto"
Cohesion: 0.25
Nodes (8): ObstacleDto, Center, Half, Id, Max, Min, Type, Yaw

### Community 92 - "🎯 Step-by-Step Working Guide"
Cohesion: 0.29
Nodes (7): 1. Launch from the Ribbon, 2. Pick Source & Target Connectors, 3. Set Obstacle Filters & Clearance, 4. Choose Geometry Preferences & Discipline, 5. 3D Preview Path, 6. Generate Elements & 1-Click Undo, 🎯 Step-by-Step Working Guide

### Community 93 - ".CreateDuctRoute"
Cohesion: 0.33
Nodes (5): BuiltInParameter, Document, Element, IReadOnlyList, DuctBuilder

### Community 94 - "IObstacle"
Cohesion: 0.33
Nodes (3): IObstacle, Bounds, Id

### Community 95 - ".Execute"
Cohesion: 0.33
Nodes (4): ElementSet, ExternalCommandData, Result, AboutCommand

### Community 96 - ".Execute"
Cohesion: 0.33
Nodes (5): BuiltInCategory, ElementSet, ExternalCommandData, Result, OpenConnectorsCommand

### Community 97 - "🛠️ Installation Guide"
Cohesion: 0.40
Nodes (5): 🛠️ Installation Guide, Option 1: 1-Click Automated Installer (Fastest), Option 2: PowerShell Automated Deployment, Option 3: Manual Compilation & Testing, Prerequisites

### Community 98 - "DuctDto"
Cohesion: 0.40
Nodes (5): DuctDto, Clearance, H, Insulation, W

### Community 99 - "PlainNodeComparer"
Cohesion: 0.67
Nodes (3): IComparer, PlainNode, PlainNodeComparer

### Community 100 - ".Extract"
Cohesion: 0.50
Nodes (3): Document, XYZ, ObstacleExtractor

## Knowledge Gaps
- **672 isolated node(s):** `netstandard2.0`, `System.Text.Json (8.0.5)`, `Microsoft.NET.Sdk`, `Id`, `Position` (+667 more)
  These have ≤1 connection - possible missing edges or undocumented components.
- **4 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `Vec3` connect `Vec3` to `SparseGrid`, `SmartMepRouter.Core.Geometry`, `RouteResult`, `ConnectorInfo`, `SpatialHash3D`, `Aabb`, `RoutingController`, `Router`, `FailureReasonCode`, `.BuildRouteObstacles`, `.CreateObstacleFromElement`, `CollisionVerificationResult`, `.Verify`, `CostModel`, `Direction3D`, `.CreatePipeRoute`, `PickedConnector`, `.Solve`, `.Show`, `.ConnectOne`, `ObbObstacle`, `CostZoneAndHydraulicsTests`, `.BlockObstacleDirectional`, `.CreateCableTrayRoute`, `.Apply`, `.Execute`, `AuditRegressionTests`, `.RoutePlainAStar`, `BatchRouteRequest`, `.Assemble`, `RouteOutcome`, `SceneLoader`, `SceneDefinition`, `.RouteAll_CrossingPairs_SecondRouteAvoidsFirst`, `.PipeRoute_3DRoutingAroundObstacles_SolvesWithZeroCollisions`, `.CreateDuctRoute`, `IObstacle`?**
  _High betweenness centrality (0.313) - this node is a cross-community bridge._
- **Why does `RoutingController` connect `RoutingController` to `MainViewModel`, `RevitActionHandler`, `PickedConnector`, `.Show`, `RoutingController.cs`, `PreparedRoute`, `IExternalCommand`, `MainView`, `Vec3`?**
  _High betweenness centrality (0.138) - this node is a cross-community bridge._
- **Why does `MainViewModel` connect `MainViewModel` to `Window`, `MepDiscipline`, `RoutingController`, `UiSmokeTests`, `UserSettings`, `RoutingController.cs`, `MainView`?**
  _High betweenness centrality (0.085) - this node is a cross-community bridge._
- **Are the 63 inferred relationships involving `Vec3` (e.g. with `.CreateCongestedPlenumScenario()` and `.CreateMechanicalRoomScenario()`) actually correct?**
  _`Vec3` has 63 INFERRED edges - model-reasoned connections that need verification._
- **Are the 42 inferred relationships involving `Aabb` (e.g. with `.FromDto()` and `.CreateCongestedPlenumScenario()`) actually correct?**
  _`Aabb` has 42 INFERRED edges - model-reasoned connections that need verification._
- **Are the 48 inferred relationships involving `SparseGrid` (e.g. with `.RouteWithWidening()` and `.Main()`) actually correct?**
  _`SparseGrid` has 48 INFERRED edges - model-reasoned connections that need verification._
- **Are the 46 inferred relationships involving `Router` (e.g. with `.Solve()` and `.Main()`) actually correct?**
  _`Router` has 46 INFERRED edges - model-reasoned connections that need verification._