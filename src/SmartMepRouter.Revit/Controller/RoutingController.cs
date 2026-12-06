using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using SmartMepRouter.Core.Connectors;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Revit.Creation;
using SmartMepRouter.Revit.Extraction;
using SmartMepRouter.Revit.Preview;
using SmartMepRouter.Revit.Services;
using SmartMepRouter.UI.ViewModels;
using SmartMepRouter.UI.Views;

namespace SmartMepRouter.Revit.Controller
{
    /// <summary>
    /// Connects the modeless <see cref="MainView"/> to Revit. Every Revit API call runs inside the
    /// <see cref="RevitActionHandler"/> on the API thread (R-A2); the path search itself is Revit-free and
    /// runs on a worker task so the UI stays responsive and cancellable (R-U3).
    /// </summary>
    public sealed class RoutingController
    {
        private readonly MainView _view;
        private readonly MainViewModel _vm;
        private readonly RevitActionHandler _handler = new RevitActionHandler();
        private readonly ExternalEvent _event;
        private readonly RoutePreviewDrawer _preview = new RoutePreviewDrawer();

        private PickedConnector? _start;
        private PickedConnector? _end;
        private PreparedRoute? _prepared;
        private IReadOnlyList<Vec3>? _route;
        private Document? _routeDocument;
        private CancellationTokenSource? _cts;
        private int _searchGeneration;

        public RoutingController(MainView view)
        {
            _view = view;
            _vm = view.ViewModel;
            _event = ExternalEvent.Create(_handler);

            _handler.ActionFailed += ex => Ui(() =>
            {
                _vm.IsBusy = false;
                _vm.IsPicking = false;
                _vm.Banner = string.Empty;
                _vm.AppendStatus("Unexpected error: " + ex.Message);
            });

            _view.PickStartRequested += (s, e) => Run(app => Pick(app, isStart: true));
            _view.PickEndRequested += (s, e) => Run(app => Pick(app, isStart: false));
            _view.PickEndPointRequested += (s, e) => Run(PickEndPoint);
            _view.PreviewRequested += (s, e) => OnPreviewClicked();
            _view.GenerateRequested += (s, e) => Run(Generate);
            _vm.PreviewInvalidated += (s, e) => { DiscardRoute(); Run(ClearPreview); };
            _view.Closed += (s, e) =>
            {
                _cts?.Cancel();
                Run(ClearPreview);
            };
        }

        private void Run(Action<UIApplication> action)
        {
            _handler.Enqueue(action);
            _event.Raise();
        }

        private void Ui(Action action) => _view.Dispatcher.BeginInvoke(action);

        private void DiscardRoute()
        {
            _route = null;
            _prepared = null;
        }

        // ---------------------------------------------------------------- pick

        private void Pick(UIApplication app, bool isStart)
        {
            UIDocument? uidoc = app.ActiveUIDocument;
            if (uidoc == null) { _vm.AppendStatus("Open a project view first."); return; }
            string which = isStart ? "start" : "end";

            _vm.IsPicking = true;
            _vm.Banner = $"Select the {which} element near the connector you want. Esc to cancel.";
            try
            {
                Reference r = uidoc.Selection.PickObject(ObjectType.Element, new ConnectorPickFilter(), $"Select {which} connector");
                Element? element = uidoc.Document.GetElement(r);
                ConnectorInfo? info = element == null ? null : ConnectorReader.GetNearestConnector(element, r.GlobalPoint);

                if (element == null || info == null || !int.TryParse(info.Id, out int connectorId))
                {
                    _vm.AppendStatus("No usable connector found on the picked element. Pick a duct, pipe, tray, terminal or equipment with connectors.");
                    return;
                }

                var picked = new PickedConnector(element.Id, connectorId, info, $"ID: {element.Id} ({element.Name})");
                Connector? live = RouteEngine.ResolveConnector(uidoc.Document, picked);
                if (live != null && live.IsConnected)
                {
                    _vm.AppendStatus($"Note: every connector on {picked.Label} is already connected; the nearest one was used.");
                }

                if (isStart)
                {
                    _start = picked;
                    _vm.StartConnectorText = picked.Label;
                    _vm.IsStartPicked = true;
                    _vm.SelectedDiscipline = picked.Info.Discipline;
                    if (picked.Info.Shape == ConnectorShape.Round) _vm.IsRound = true;
                    else if (picked.Info.Shape == ConnectorShape.Rectangular) _vm.IsRectangular = true;
                }
                else
                {
                    _end = picked;
                    _vm.EndConnectorText = picked.Label;
                    _vm.IsEndPicked = true;
                }

                string size = DescribeSize(picked.Info);
                _vm.AppendStatus($"Picked {which} ({picked.Info.Discipline}{(size.Length > 0 ? ", " + size : "")}) {picked.Label}");
                AfterEndpointChanged();
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                _vm.AppendStatus($"Pick {which} cancelled.");
            }
            finally
            {
                _vm.Banner = string.Empty;
                _vm.IsPicking = false;
            }
        }

        private void PickEndPoint(UIApplication app)
        {
            UIDocument? uidoc = app.ActiveUIDocument;
            if (uidoc == null) return;

            _vm.IsPicking = true;
            _vm.Banner = "Click a point on any face (wall, floor, ceiling, equipment) for the open end of the run. Esc to cancel.";
            try
            {
                Reference r = uidoc.Selection.PickObject(ObjectType.PointOnElement, "Pick the free end point");
                _end = PickedConnector.FreePoint(r.GlobalPoint, r.ElementId);
                _vm.EndConnectorText = _end.Label;
                _vm.IsEndPicked = true;
                _vm.AppendStatus($"Picked free end {_end.Label}. The run will end open (no connection).");
                AfterEndpointChanged();
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                _vm.AppendStatus("Pick end point cancelled.");
            }
            finally
            {
                _vm.Banner = string.Empty;
                _vm.IsPicking = false;
            }
        }

        private void AfterEndpointChanged()
        {
            // Re-picking must always discard the old preview (previously true→true did not invalidate).
            _vm.NotifyEndpointChanged();
            DiscardRoute();

            string? error = RouteEngine.Validate(_start, _end);
            _vm.EndpointError = error ?? string.Empty;

            if (error == null && _start != null && _end != null && !_end.IsFreePoint)
            {
                ConnectorInfo a = _start.Info, b = _end.Info;
                bool sizeDiffers = Math.Abs(a.WidthFeet - b.WidthFeet) > 0.01 || Math.Abs(a.HeightFeet - b.HeightFeet) > 0.01 ||
                                   Math.Abs(a.DiameterFeet - b.DiameterFeet) > 0.01 || a.Shape != b.Shape;
                if (sizeDiffers)
                    _vm.AppendStatus($"Note: sizes differ (start {DescribeSize(a)}, end {DescribeSize(b)}). The run uses the start size; add a transition at the end if needed.");
                if (!string.IsNullOrEmpty(a.SystemClassification) && !string.IsNullOrEmpty(b.SystemClassification) &&
                    a.SystemClassification != b.SystemClassification)
                    _vm.AppendStatus($"Warning: system types differ (start {a.SystemClassification}, end {b.SystemClassification}). Revit may refuse to join them.");
            }
        }

        // ------------------------------------------------------------- preview

        private void OnPreviewClicked()
        {
            if (_vm.IsBusy)
            {
                _cts?.Cancel();
                _vm.AppendStatus("Cancelling search…");
                return;
            }
            Run(StartPreview);
        }

        private void StartPreview(UIApplication app)
        {
            if (_start == null || _end == null) return;
            Document? doc = app.ActiveUIDocument?.Document;
            if (doc == null) return;

            // The preview DirectShape is a generic model; clear it before extraction so it is never an obstacle.
            _preview.Clear(doc);
            DiscardRoute();
            _vm.IsPreviewReady = false;

            if (RouteEngine.HasMoved(doc, _start) || RouteEngine.HasMoved(doc, _end))
            {
                _vm.AppendStatus("A picked connector moved or was deleted since it was picked. Pick it again.");
                return;
            }

            _vm.IsBusy = true;
            RouteSettings settings = RouteSettings.From(_vm);
            PreparedRoute prepared = RouteEngine.Prepare(doc, _start, _end, settings);

            ExtractionResult extraction = prepared.Extraction;
            foreach (string warning in extraction.Warnings)
            {
                _vm.AppendStatus("Warning: " + warning);
                if (warning.Contains("not loaded") || warning.Contains("Error reading linked")) _vm.Banner = warning;
            }
            _vm.AppendStatus($"{extraction.TotalObstacleCount} obstacles ({extraction.HostObstacleCount} host, {extraction.LinkObstacleCount} linked) in {extraction.Duration.TotalMilliseconds:F0} ms");

            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;
            int generation = ++_searchGeneration;

            Task.Run(() => RouteEngine.Solve(prepared, token), token)
                .ContinueWith(task => Ui(() => OnSearchDone(task, prepared, doc, generation)));
        }

        private void OnSearchDone(Task<RouteOutcome> task, PreparedRoute prepared, Document doc, int generation)
        {
            _vm.IsBusy = false;
            if (generation != _searchGeneration) return; // a newer search superseded this one

            if (task.IsCanceled || (task.IsFaulted && task.Exception?.GetBaseException() is OperationCanceledException))
            {
                _vm.AppendStatus("Search cancelled.");
                return;
            }
            if (task.IsFaulted)
            {
                _vm.AppendStatus("Search failed: " + task.Exception?.GetBaseException().Message);
                return;
            }

            RouteOutcome outcome = task.Result;
            foreach (string m in outcome.Messages) _vm.AppendStatus(m);

            if (!outcome.Success)
            {
                if (outcome.BlockingElementIds.Count > 0)
                {
                    _vm.Banner = $"Obstructed by: {string.Join(", ", outcome.BlockingElementIds.Take(8))}{(outcome.BlockingElementIds.Count > 8 ? "…" : "")} (host elements selected in the view)";
                    List<ElementId> hostIds = RouteEngine.ParseHostIds(outcome.BlockingElementIds);
                    if (hostIds.Count > 0)
                        Run(app => app.ActiveUIDocument?.Selection.SetElementIds(hostIds));
                }
                return;
            }

            _route = outcome.Path;
            _prepared = prepared;
            _routeDocument = doc;

            Run(app =>
            {
                if (_route == null || app.ActiveUIDocument == null) return; // invalidated while queued
                _preview.Show(app.ActiveUIDocument.Document, _route);
                _vm.IsPreviewReady = true;
            });
        }

        private void ClearPreview(UIApplication app)
        {
            Document? doc = app.ActiveUIDocument?.Document;
            if (doc != null) _preview.Clear(doc);
        }

        // ------------------------------------------------------------ generate

        private void Generate(UIApplication app)
        {
            if (_route == null || _prepared == null || _start == null || _end == null) return;

            UIDocument? uidoc = app.ActiveUIDocument;
            Document? doc = uidoc?.Document;
            if (uidoc == null || doc == null || !ReferenceEquals(doc, _routeDocument))
            {
                _vm.AppendStatus("The active document changed since the preview. Run Preview Path again.");
                return;
            }
            if (RouteEngine.HasMoved(doc, _start) || RouteEngine.HasMoved(doc, _end))
            {
                _vm.AppendStatus("A connector moved since the preview. Run Preview Path again.");
                _preview.Clear(doc);
                DiscardRoute();
                _vm.IsPreviewReady = false;
                return;
            }

            _vm.IsBusy = true;
            try
            {
                _preview.Clear(doc);
                DuctCreationResult result = RouteEngine.Build(doc, _prepared, _route);
                string noun = RouteEngine.NounFor(_prepared.Settings.Discipline);

                if (result.Success)
                {
                    _vm.AppendStatus($"Created {result.DuctIds.Count} {noun} and {result.FittingIds.Count} fittings. Ctrl+Z undoes them in one step.");
                    foreach (string warning in result.Warnings) _vm.AppendStatus("Warning: " + warning);

                    if (_vm.SelectAfterGenerate)
                        uidoc.Selection.SetElementIds(result.DuctIds.Concat(result.FittingIds).ToList());

                    DiscardRoute();
                    _vm.IsPreviewReady = false;
                }
                else
                {
                    string failureMsg = "Generation failed, model unchanged: " + result.ErrorMessage;
                    if (result.FailingElementIds.Count > 0)
                    {
                        failureMsg += $" (Failing element IDs: {string.Join(", ", result.FailingElementIds)})";
                        uidoc.Selection.SetElementIds(result.FailingElementIds.Where(id => doc.GetElement(id) != null).ToList());
                    }
                    _vm.AppendStatus(failureMsg);
                    _preview.Show(doc, _route); // keep the route so the user can retry
                }
            }
            finally
            {
                _vm.IsBusy = false;
            }
        }

        // ------------------------------------------------------------- helpers

        private static string DescribeSize(ConnectorInfo i)
        {
            if (i.Shape == ConnectorShape.Round && i.DiameterFeet > 0) return $"Ø{Core.Geometry.Units.FeetToMm(i.DiameterFeet):F0}";
            if (i.WidthFeet > 0 && i.HeightFeet > 0) return $"{Core.Geometry.Units.FeetToMm(i.WidthFeet):F0}×{Core.Geometry.Units.FeetToMm(i.HeightFeet):F0}";
            return string.Empty;
        }
    }
}
