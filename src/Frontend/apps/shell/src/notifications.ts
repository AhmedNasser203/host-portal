import { HubConnectionBuilder, LogLevel } from "@microsoft/signalr";
import type { NotificationSeverity } from "@host-portal/portal-sdk";
import { useEffect, useState } from "react";

export interface PortalNotification {
  id: string;
  title: string;
  message: string;
  severity: NotificationSeverity;
  sourceSystem?: string | null;
  link?: string | null;
  createdAt: string;
}

/** Live notifications from the host's SignalR hub. The shell works without them if the hub cannot be reached. */
export function useLiveNotifications(onNotification: (n: PortalNotification) => void, enabled: boolean): boolean {
  const [connected, setConnected] = useState(false);

  useEffect(() => {
    if (!enabled) return;
    const connection = new HubConnectionBuilder()
      .withUrl("/hubs/notifications")
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    connection.on("notification", onNotification);
    connection.onreconnected(() => setConnected(true));
    connection.onclose(() => setConnected(false));
    let stopped = false;
    connection.start()
      .then(() => !stopped && setConnected(true))
      .catch((error: unknown) => console.warn("Live notifications are not available", error));
    return () => {
      stopped = true;
      void connection.stop();
    };
  }, [onNotification, enabled]);

  return connected;
}
