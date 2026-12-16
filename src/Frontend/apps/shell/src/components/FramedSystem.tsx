import { createFrameBridge, joinPath, type FrameBridge } from "@host-portal/portal-sdk";
import { useEffect, useRef, useState } from "react";
import type { SystemViewProps } from "./SystemView";

/**
 * Shows a system in an iframe on the portal's own origin (through the gateway). Pages that load the bridge client
 * (/portal-bridge/v1.js) get the user, the theme and their base path, and keep the shell's address bar and the
 * frame's height in step. Pages without it still work; they just do not talk to the shell.
 */
export function FramedSystem(props: SystemViewProps) {
  const { system } = props;
  const frame = useRef<HTMLIFrameElement>(null);
  const bridge = useRef<FrameBridge | null>(null);
  const latest = useRef(props);
  latest.current = props;
  const reportedPath = useRef(props.path);
  const connected = useRef(false);
  const [src] = useState(() => joinPath(system.basePath, props.path));
  const [height, setHeight] = useState<number | null>(null);

  useEffect(() => {
    bridge.current = createFrameBridge({
      frame: frame.current!,
      systemId: system.id,
      basePath: system.basePath,
      getContext: () => ({ path: reportedPath.current, user: latest.current.user, theme: latest.current.theme }),
      onReady: () => { connected.current = true; },
      onNavigated: (path, title) => {
        reportedPath.current = path;
        latest.current.onPathChange(path, true);
        if (frame.current && title) frame.current.title = `${system.name} · ${title}`;
      },
      onNavigate: (target) => latest.current.onNavigate(target),
      onResize: setHeight,
      onNotify: (toast) => latest.current.onToast(toast),
    });
    return () => bridge.current?.dispose();
  }, [system.id, system.basePath, system.name]);

  useEffect(() => bridge.current?.sendTheme(props.theme), [props.theme]);

  // The address bar changed (back button, a link, a typed URL): ask the page to follow.
  useEffect(() => {
    if (props.path === reportedPath.current) return;
    reportedPath.current = props.path;
    if (connected.current) bridge.current?.navigate(props.path);
    else if (frame.current) frame.current.src = joinPath(system.basePath, props.path);
  }, [props.path, system.basePath]);

  return (
    <div className="system framed" data-system-id={system.id}>
      <iframe ref={frame} src={src} title={system.name}
        style={height ? { height: `max(100%, ${height}px)` } : undefined} />
    </div>
  );
}
