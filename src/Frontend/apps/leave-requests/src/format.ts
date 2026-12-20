import type { LeaveRequest } from "./api";

const fmt = new Intl.DateTimeFormat(undefined, { day: "numeric", month: "short", year: "numeric" });

/** "6 Jan 2031" from "2031-01-06". */
export const day = (iso: string) => fmt.format(new Date(iso + "T00:00:00"));

/** One day, or "from – to". */
export const dates = (r: LeaveRequest) => (r.from === r.to ? day(r.from) : `${day(r.from)} – ${day(r.to)}`);
