import { HubConnectionBuilder, LogLevel } from "@microsoft/signalr";
import type { NotificationSeverity } from "@host-portal/portal-sdk";
import { ref, watch, type Ref } from "vue";

export interface PortalNotification {
  id: string;
  title: string;
  message: string;
  severity: NotificationSeverity;
  sourceSystem?: string | null;
  link?: string | null;
  createdAt: string;
}

/**
 * Live notifications from the host's SignalR hub, connected while `enabled` is true (once the user is signed in).
 * The shell works without them if the hub cannot be reached. `onAccessChanged` runs when an admin changes the
 * signed-in person's roles or switches their account off (hosts that never send "access-changed" simply never call it).
 */
export function useLiveNotifications(
  onNotification: (n: PortalNotification) => void,
  enabled: Ref<boolean>,
  onAccessChanged?: () => void,
) {
  const connected = ref(false);

  watch(enabled, (on, _, onCleanup) => {
    if (!on) return;
    const connection = new HubConnectionBuilder()
      .withUrl("/hubs/notifications")
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    connection.on("notification", onNotification);
    if (onAccessChanged) connection.on("access-changed", onAccessChanged);
    connection.onreconnected(() => { connected.value = true; });
    connection.onclose(() => { connected.value = false; });
    let stopped = false;
    connection.start()
      .then(() => { if (!stopped) connected.value = true; })
      .catch((error: unknown) => console.warn("Live notifications are not available", error));
    // Runs when enabled turns false again or the component that called this goes away.
    onCleanup(() => {
      stopped = true;
      void connection.stop();
    });
  }, { immediate: true });

  return connected;
}
