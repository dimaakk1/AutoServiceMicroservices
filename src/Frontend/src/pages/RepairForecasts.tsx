import { useEffect, useState } from "react";
import type { ReactNode } from "react";
import { Activity, ArrowLeft, CalendarDays, Car, Clock3, Cpu, Wrench } from "lucide-react";
import { Link, useParams } from "react-router-dom";
import api from "../api/api";
import { getOrdersWithItems } from "../api/order";
import { getVehicles } from "../api/vehicle";
import type { Vehicle } from "../api/vehicle";
import { OrderForecast } from "../components/OrderForecast";
import { PageHeader } from "../components/PageHeader";
import { Button } from "../components/ui/button";
import { useAuth } from "../lib/auth-context";

type ForecastOrder = {
  orderId: number;
  orderDate: string;
  status: string;
  vehicleId?: string | null;
  vehicleDisplayName?: string | null;
  mechanicId?: string | null;
  mechanicName?: string | null;
  plannedCompletionAt?: string | null;
  items?: { productName: string; quantity: number }[];
};

const orderDateFormat = new Intl.DateTimeFormat("uk-UA", { dateStyle: "medium", timeStyle: "short" });

function formatDate(value?: string | null) {
  const date = value ? new Date(value) : null;
  return date && Number.isFinite(date.getTime()) ? orderDateFormat.format(date) : "Не вказано";
}

function getBlockers(order: ForecastOrder, admin: boolean, garage?: Vehicle[] | null, risk = admin): ReactNode[] {
  if (order.status === "Completed") return ["Ремонт уже завершено."];
  if (order.status === "Cancelled") return ["Замовлення скасовано."];
  const reasons: ReactNode[] = [];
  if (risk && !order.plannedCompletionAt) reasons.push("Збережи плановий термін у таблиці замовлень.");
  if (!order.mechanicId?.trim()) reasons.push("Майстра ще не призначено.");
  if (!order.items?.length) reasons.push("У замовленні немає послуг.");
  if (!order.vehicleId) reasons.push("До замовлення не прив’язано автомобіль.");
  else if (!admin) {
    const vehicle = garage?.find(({ id }) => id.toLowerCase() === order.vehicleId?.toLowerCase());
    if (garage === undefined) reasons.push("Перевіряємо дані автомобіля…");
    else if (garage === null) reasons.push("Не вдалося перевірити гараж. Онови сторінку й спробуй ще раз.");
    else if (!vehicle) reasons.push("Автомобіля з цього запису немає в гаражі.");
    else if (!Number.isInteger(vehicle.mileageKm) || (vehicle.mileageKm ?? -1) < 0) reasons.push(
      <>У профілі авто не вказано пробіг. <Link className="text-accent underline" to={`/my-vehicles/${vehicle.id}/edit`}>Додати пробіг</Link></>,
    );
  }
  return reasons;
}

export default function RepairForecasts({ admin = false }: { admin?: boolean }) {
  const { user } = useAuth();
  const { orderId } = useParams();
  return <ForecastWorkspace key={`${user?.id}:${admin}:${orderId}`} admin={admin} orderId={Number(orderId)} />;
}

function ForecastWorkspace({ admin, orderId }: { admin: boolean; orderId: number }) {
  const [retry, setRetry] = useState(0);
  const [garage, setGarage] = useState<Vehicle[] | null>();
  const [loaded, setLoaded] = useState<{ key: string; orders: ForecastOrder[]; hasMore: boolean; failed?: boolean }>();
  const loadKey = `${orderId}:${retry}`;

  useEffect(() => {
    if (admin) return;
    const controller = new AbortController();
    getVehicles(AbortSignal.any([controller.signal, AbortSignal.timeout(8000)]))
      .then(({ data }) => { if (!controller.signal.aborted) setGarage(data); })
      .catch(() => { if (!controller.signal.aborted) setGarage(null); });
    return () => controller.abort();
  }, [admin]);

  useEffect(() => {
    const controller = new AbortController();
    async function loadOrders() {
      try {
        if (!Number.isSafeInteger(orderId) || orderId < 1) throw new Error("Invalid order ID");
        let orders: ForecastOrder[];
        if (admin) {
          const order = (await api.get<ForecastOrder>(`/Orders/Order/${orderId}`, {
            signal: controller.signal, timeout: 12000,
          })).data;
          const items = (await api.get<{ productId: number; quantity: number }[]>(`/Orders/OrderItem/order/${orderId}`, {
            signal: controller.signal, timeout: 12000,
          })).data;
          orders = [{ ...order, items: items.map((item) => ({ productName: `Послуга #${item.productId}`, quantity: item.quantity })) }];
        } else {
          orders = (await getOrdersWithItems(AbortSignal.any([controller.signal, AbortSignal.timeout(12000)]))).data as ForecastOrder[];
          orders = orders.filter((order) => order.orderId === orderId);
        }
        const result = { orders, hasMore: false };
        if (!controller.signal.aborted) setLoaded({ key: loadKey, ...result });
      } catch {
        if (!controller.signal.aborted) setLoaded({ key: loadKey, orders: [], hasMore: false, failed: true });
      }
    }
    void loadOrders();
    return () => controller.abort();
  }, [admin, loadKey, orderId]);

  const current = loaded?.key === loadKey ? loaded : undefined;
  const orders = current?.orders ?? [];
  const selected = orders[0];
  const returnPath = admin ? "/admin/orders" : "/my-bookings";
  const ModelIcon = admin ? Activity : Clock3;

  return (
    <div className="min-h-screen bg-muted/20">
      <PageHeader eyebrow={admin ? "Адмін-панель / машинне навчання" : "Особистий кабінет / машинне навчання"}
        title="Прогноз ремонту"
        description={admin ? "Орієнтовна тривалість роботи та ймовірність затримки для цього замовлення." : "Дізнайся орієнтовну тривалість ремонту для свого замовлення."}>
        <Button asChild variant="outline"><Link to={returnPath}><ArrowLeft /> {admin ? "До замовлень" : "Мої записи"}</Link></Button>
      </PageHeader>

      <div className="container max-w-6xl space-y-6 py-8 md:py-12">
        <section className="grid min-w-0 gap-6 lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)]" aria-label="Прогноз для замовлення">
          <div className="min-w-0 space-y-4 border border-border bg-card p-5 sm:p-7">
            <div className="flex items-center gap-3">
              <div className="grid size-10 place-items-center border border-accent/30 bg-accent/10 text-accent"><Wrench className="size-5" aria-hidden="true" /></div>
              <div><p className="technical-label">Дані ремонту</p><h2 className="text-xl">Замовлення #{orderId}</h2></div>
            </div>
            {!current ? <p role="status" className="text-sm text-muted-foreground">Завантажуємо замовлення…</p> : current.failed ? (
              <div className="space-y-3"><p role="alert" className="text-sm text-muted-foreground">Не вдалося завантажити замовлення.</p>
                <Button variant="outline" size="sm" onClick={() => setRetry((value) => value + 1)}>Спробувати ще раз</Button></div>
            ) : selected ? (
              <>
                <dl className="grid gap-3 border-t border-border pt-4 sm:grid-cols-2">
                  <div><dt className="flex items-center gap-2 text-xs text-muted-foreground"><Car className="size-4 text-accent" aria-hidden="true" /> Автомобіль</dt><dd className="mt-1 break-words text-sm font-medium">{selected.vehicleDisplayName || "Не вказано"}</dd></div>
                  <div><dt className="flex items-center gap-2 text-xs text-muted-foreground"><CalendarDays className="size-4 text-accent" aria-hidden="true" /> Дата запису</dt><dd className="mt-1 text-sm font-medium">{formatDate(selected.orderDate)}</dd></div>
                  <div><dt className="text-xs text-muted-foreground">Майстер</dt><dd className="mt-1 text-sm font-medium">{selected.mechanicName || (selected.mechanicId ? "Призначено" : "Не призначено")}</dd></div>
                  {admin && <div><dt className="text-xs text-muted-foreground">Планове завершення</dt><dd className="mt-1 text-sm font-medium">{formatDate(selected.plannedCompletionAt)}</dd></div>}
                  <div className="sm:col-span-2"><dt className="text-xs text-muted-foreground">Послуги</dt><dd className="mt-1 break-words text-sm">{selected.items?.map((item) => `${item.productName} × ${item.quantity}`).join(", ") || "Не додано"}</dd></div>
                </dl>
              </>
            ) : <p className="text-sm text-muted-foreground">Замовлення не знайдено або немає доступу до нього.</p>}
          </div>

          {selected ? (
            <div className="min-w-0 space-y-4">
              <OrderForecast key={`duration:${selected.orderId}:${selected.status}`} orderId={selected.orderId} kind="duration" variant="panel" blockedBy={getBlockers(selected, admin, garage, false)} />
              {admin && <OrderForecast key={`risk:${selected.orderId}:${selected.status}:${selected.plannedCompletionAt}`} orderId={selected.orderId} kind="risk" variant="panel" blockedBy={getBlockers(selected, admin, garage, true)} />}
            </div>
          ) : (
            <div className="grid min-h-48 place-items-center border border-dashed border-accent/30 bg-card/60 p-6 text-center">
              <div><ModelIcon className="mx-auto mb-3 size-7 text-accent" aria-hidden="true" /><h2 className="text-xl">Результат прогнозу</h2><p className="mt-2 text-sm text-muted-foreground">Тут з’явиться прогноз для вибраного замовлення.</p></div>
            </div>
          )}
        </section>

        <aside className="flex items-start gap-4 border border-border bg-card/70 p-5" aria-label="Як працює модель">
          <Cpu className="mt-0.5 size-5 shrink-0 text-accent" aria-hidden="true" />
          <div><h2 className="text-base">Як працює прогноз</h2><p className="mt-1 text-sm leading-relaxed text-muted-foreground">
            {admin ? "Ridge оцінює тривалість роботи без планового терміну. Логістична регресія додатково враховує час до погодженого завершення й оцінює ризик затримки. Обидва прогнози є оцінками, а не гарантією." : "Модель Ridge враховує послуги, дані автомобіля, час запису й майстра. Вона оцінює тривалість роботи, а не точний час видачі автомобіля."}
          </p></div>
        </aside>
      </div>
    </div>
  );
}
