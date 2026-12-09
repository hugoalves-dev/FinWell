import { useEffect } from "react";
import { getModelContext, registerWebMcpTools } from "./register";

/** Exposes the read and simulation tools to an in-browser agent while enabled; aborting unregisters them. */
export function useWebMcp(enabled: boolean) {
  useEffect(() => {
    if (!enabled) return;
    const context = getModelContext();
    if (!context) return;
    const controller = new AbortController();
    registerWebMcpTools(context, controller.signal);
    return () => controller.abort();
  }, [enabled]);
}
