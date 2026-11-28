import { useCallback, useEffect, useId, useRef, useState } from "react";
import type { ReactNode } from "react";
import { Activity, Clock3, LoaderCircle } from "lucide-react";
import { Link } from "react-router-dom";
import { getDelayRisk, getEstimatedDuration } from "../api/order";
import { Button } from "./ui/button";

type ForecastState =
  | { status: "idle" | "loading" | "unavailable" | "error" }
  | { status: "ready"; value: number };

const formatPercent = new Intl.NumberFormat("uk-UA", { style: "percent", maximumFractionDigits: 1 });

function formatDuration(value: number) {
  const minutes = Math.round(value);
  if (minutes < 1) return "менше 1 хв";
  if (minutes < 60) return `${minutes} хв`;
  return `${Math.floor(minutes / 60)} год${minutes % 60 ? ` ${minutes % 60} хв` : ""}`;
}

export function OrderForecast({ orderId, kind, blockedBy = [], variant = "inline", detailsPath }: {
  orderId: number;
  kind: "duration" | "risk";
  blockedBy?: ReactNode[];
  variant?: "inline" | "panel";
  detailsPath?: string;
}) {
  const [state, setState] = useState<ForecastState>({ status: "idle" });
  const activeRequest = useRef<AbortController | null>(null);
  const isDuration = kind === "duration";
  const isBlocked = blockedBy.length > 0;
  const reasonsId = useId();
  const isPanel = variant === "panel";
  const Icon = isDuration ? Clock3 : Activity;

  useEffect(() => () => {
    activeRequest.current?.abort();
    activeRequest.current = null;
  }, []);

  const loadForecast = useCallback(async () => {
    if (isBlocked || activeRequest.current) return;
    const request = new AbortController();
    activeRequest.current = request;
    setState({ status: "loading" });

    try {
      const getForecast = isDuration ? getEstimatedDuration : getDelayRisk;
      const value = await getForecast(orderId, request.signal);
      if (!request.signal.aborted) {
        setState(value === null ? { status: "unavailable" } : { status: "ready", value });
      }
    } catch {
      if (!request.signal.aborted) setState({ status: "error" });
    } finally {
      if (activeRequest.current === request) activeRequest.current = null;
    }
  }, [isBlocked, isDuration, orderId]);

  useEffect(() => {
    if (isPanel && !isBlocked) void loadForecast();
  }, [isPanel, isBlocked, loadForecast]);

  if (isPanel) {
    const ready = !isBlocked && state.status === "ready";
    const percent = ready && !isDuration ? state.value * 100 : null;
    return (
      <div className="border border-accent/30 bg-gradient-to-br from-accent/10 via-card to-card p-5 sm:p-7">
        <div className="flex items-center gap-3 border-b border-border pb-4">
          <div className="grid size-10 place-items-center border border-accent/30 bg-accent/10 text-accent"><Icon className="size-5" aria-hidden="true" /></div>
          <div>
            <p className="technical-label">Результат моделі</p>
            <h2 className="text-xl">{isDuration ? "Орієнтовна тривалість" : "Ймовірність затримки"}</h2>
          </div>
        </div>
        <div className="py-5" role="status">
          {isBlocked ? (
            <div id={reasonsId}>
              <p className="font-semibold">Поки не можна розрахувати прогноз</p>
              <ul className="mt-2 list-disc space-y-1 pl-5 text-sm text-muted-foreground">
                {blockedBy.map((reason, index) => <li key={index}>{reason}</li>)}
              </ul>
            </div>
          ) : ready ? (
            <>
              <p className="font-display text-5xl tabular-nums text-accent sm:text-6xl">
                {isDuration ? formatDuration(state.value) : formatPercent.format(state.value)}
              </p>
              {percent !== null && (
                <div className="mt-4">
                  <div className="h-2 overflow-hidden bg-muted" role="meter" aria-label="Ймовірність затримки" aria-valuemin={0} aria-valuemax={100} aria-valuenow={percent}>
                    <div className="h-full bg-accent motion-safe:transition-[width]" style={{ width: `${percent}%` }} />
                  </div>
                  <div className="mt-1 flex justify-between text-xs text-muted-foreground" aria-hidden="true"><span>0%</span><span>100%</span></div>
                </div>
              )}
              <p className="mt-3 text-sm text-muted-foreground">{isDuration ? "Оцінка тривалості роботи, не час видачі авто." : "Відносно погодженого терміну завершення."}</p>
            </>
          ) : (
            <p className="text-sm text-muted-foreground">
              {state.status === "loading" ? "Розраховуємо прогноз…" :
                state.status === "error" ? "Не вдалося отримати прогноз. Спробуйте ще раз." :
                state.status === "unavailable" ? "Прогноз недоступний. Можливо, бракує даних про авто або сервіс тимчасово недоступний." :
                "Запусти розрахунок, щоб отримати прогноз для вибраного замовлення."}
            </p>
          )}
        </div>
        <Button type="button" variant="accent" className="w-full whitespace-normal sm:w-auto" onClick={loadForecast}
          disabled={isBlocked || state.status === "loading"} aria-describedby={isBlocked ? reasonsId : undefined}>
          {state.status === "loading" && <LoaderCircle className="motion-safe:animate-spin" aria-hidden="true" />}
          {ready ? "Оновити прогноз" : isDuration ? "Оцінити тривалість" : "Перевірити ризик затримки"}
        </Button>
      </div>
    );
  }

  return (
      <Button asChild size="sm" variant="outline">
        <Link to={detailsPath ?? `${isDuration ? "/repair-forecasts" : "/admin/repair-forecasts"}/${orderId}`}>
        {isDuration ? "Оцінити тривалість" : "Перевірити ризик затримки"}
        </Link>
      </Button>
  );
}
