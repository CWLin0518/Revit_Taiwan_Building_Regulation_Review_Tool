using System;
using System.Collections.Generic;
using System.Windows.Interop;
using Autodesk.Revit.UI;
using BuildingRegulationReview.FireReview;
using BuildingRegulationReview.RegionEditor;

namespace BuildingRegulationReview
{
    /// <summary>
    /// 圖說製作 (spec 12, P4-T05): picks a review package and opens the 圖說 window. Every read and
    /// write of the model happens in the window's requests, which run here, in Revit's API context,
    /// through one ExternalEvent.
    /// </summary>
    /// <remarks>
    /// Panel item only — 原則 2 keeps new tools off the Ribbon, so this is not an
    /// <c>IExternalCommand</c>. The MCP tools call
    /// <see cref="FireReview.FireReviewDocumentModel"/> directly, which is the same code this window
    /// runs (原則 1).
    /// </remarks>
    internal static class FireReviewDocumentCommand
    {
        private const string DialogTitle = "防火檢討圖說製作";

        private static FireReviewDocumentWindow _window;
        private static ExternalEvent _event;
        private static RequestHandler _handler;

        /// <summary>檢討面板的進入點。</summary>
        internal static Result Run(UIApplication application, ref string message)
        {
            var document = application.ActiveUIDocument?.Document;
            if (document == null)
            {
                message = "請先開啟 Revit 專案。";
                return Result.Failed;
            }

            if (_window != null)
            {
                _window.Activate();
                return Result.Succeeded;
            }

            var choice = ReviewPackagePicker.Choose(application, document, DialogTitle,
                "這個專案還沒有建立 Area Plan 的檢討套件，請先執行「防火區劃設定」、「開始檢討」，再製作圖說。",
                PackagePickerMessages.DocumentPrompt, PackagePickerMessages.DocumentAccept);
            if (choice == null) return Result.Cancelled;

            _handler = new RequestHandler();
            _event = ExternalEvent.Create(_handler);
            _window = new FireReviewDocumentWindow(choice.PackageId, choice.Label)
            {
                Post = action =>
                {
                    _handler.Enqueue(action);
                    _event?.Raise();
                }
            };
            new WindowInteropHelper(_window).Owner = application.MainWindowHandle;
            _window.Closed += (_, __) =>
            {
                _event?.Dispose();
                _event = null;
                _handler = null;
                _window = null;
            };
            _window.Show();
            _window.RequestScan();
            return Result.Succeeded;
        }

        /// <summary>Runs the window's requests in order, in Revit's API context.</summary>
        private sealed class RequestHandler : IExternalEventHandler
        {
            private readonly Queue<Action<UIApplication>> _queue = new Queue<Action<UIApplication>>();
            private readonly object _gate = new object();

            public void Enqueue(Action<UIApplication> action)
            {
                lock (_gate) _queue.Enqueue(action);
            }

            public void Execute(UIApplication application)
            {
                while (true)
                {
                    Action<UIApplication> next;
                    lock (_gate)
                    {
                        if (_queue.Count == 0) return;
                        next = _queue.Dequeue();
                    }

                    try
                    {
                        next(application);
                    }
                    catch (Exception exception)
                    {
                        // The use case already turns its own failures into a reported result, so
                        // anything that reaches here is the window's own code; it must not take the
                        // panel's event handler down with it.
                        TaskDialog.Show(DialogTitle, "操作失敗：" + exception.Message);
                    }
                }
            }

            public string GetName() => "防火檢討圖說製作";
        }
    }
}
