using Godot;
using SingleDog.Util;
using System;
using System.Reflection;

namespace SingleDog.Services;

internal static class MapEventRefreshService
{
    public static void RebindEventRoomToLocalEvent(Node eventRoomNode)
    {
        try
        {
            var eventRoomType = eventRoomNode.GetType();
            var eventField = eventRoomType.GetField("_event", BindingFlags.NonPublic | BindingFlags.Instance);
            if (eventField == null)
            {
                return;
            }

            object? oldEvent = eventField.GetValue(eventRoomNode);
            if (oldEvent == null)
            {
                return;
            }

            var runManagerType = Type.GetType("MegaCrit.Sts2.Core.Runs.RunManager, sts2");
            var runManager = runManagerType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var eventSync = runManager?.GetType().GetProperty("EventSynchronizer", BindingFlags.Public | BindingFlags.Instance)?.GetValue(runManager);
            var getLocalEvent = eventSync?.GetType().GetMethod("GetLocalEvent", BindingFlags.Public | BindingFlags.Instance);
            object? newEvent = getLocalEvent?.Invoke(eventSync, null);
            if (newEvent == null || ReferenceEquals(newEvent, oldEvent))
            {
                return;
            }

            var stateChangedEvent = oldEvent.GetType().GetEvent("StateChanged", BindingFlags.Public | BindingFlags.Instance);
            var enteringCombatEvent = oldEvent.GetType().GetEvent("EnteringEventCombat", BindingFlags.Public | BindingFlags.Instance);
            var refreshMethod = eventRoomType.GetMethod("RefreshEventState", BindingFlags.NonPublic | BindingFlags.Instance);
            var enteringMethod = eventRoomType.GetMethod("OnEnteringEventCombat", BindingFlags.NonPublic | BindingFlags.Instance);

            if (stateChangedEvent != null && refreshMethod != null)
            {
                var handler = Delegate.CreateDelegate(stateChangedEvent.EventHandlerType!, eventRoomNode, refreshMethod, false);
                if (handler != null)
                {
                    stateChangedEvent.RemoveEventHandler(oldEvent, handler);
                }
            }

            if (enteringCombatEvent != null && enteringMethod != null)
            {
                var handler = Delegate.CreateDelegate(enteringCombatEvent.EventHandlerType!, eventRoomNode, enteringMethod, false);
                if (handler != null)
                {
                    enteringCombatEvent.RemoveEventHandler(oldEvent, handler);
                }
            }

            eventField.SetValue(eventRoomNode, newEvent);

            if (stateChangedEvent != null && refreshMethod != null)
            {
                var handler = Delegate.CreateDelegate(stateChangedEvent.EventHandlerType!, eventRoomNode, refreshMethod, false);
                if (handler != null)
                {
                    stateChangedEvent.AddEventHandler(newEvent, handler);
                }
            }

            if (enteringCombatEvent != null && enteringMethod != null)
            {
                var handler = Delegate.CreateDelegate(enteringCombatEvent.EventHandlerType!, eventRoomNode, enteringMethod, false);
                if (handler != null)
                {
                    enteringCombatEvent.AddEventHandler(newEvent, handler);
                }
            }

            refreshMethod?.Invoke(eventRoomNode, new[] { newEvent });
            SingleDog.MainFile.Logger.Info("[MapSwitch] event room rebound to current local event.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[MapSwitch] event room rebind failed: {ex.Message}");
        }
    }
}
