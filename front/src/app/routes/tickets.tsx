import { useCallback, useState } from 'react';
import WarningAmberRounded from '@mui/icons-material/WarningAmberRounded';
import ForumOutlined from '@mui/icons-material/ForumOutlined';
import InboxOutlined from '@mui/icons-material/InboxOutlined';
import LogoutRounded from '@mui/icons-material/LogoutRounded';
import RefreshRounded from '@mui/icons-material/RefreshRounded';
import SupportAgentRounded from '@mui/icons-material/SupportAgentRounded';
import Alert from '@mui/material/Alert';
import Avatar from '@mui/material/Avatar';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Container from '@mui/material/Container';
import Paper from '@mui/material/Paper';
import Skeleton from '@mui/material/Skeleton';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { alpha } from '@mui/material/styles';
import { Navigate } from 'react-router-dom';
import type { Session } from '@/features/auth/auth-api';
import { useSession } from '@/features/auth/session';
import { NotificationBell } from '@/features/notification/notification-bell';
import { CreateTicketForm } from '@/features/ticket/create-ticket-form';
import { useTickets } from '@/features/ticket/hooks/tickets';
import { ticketStatuses, ticketStatusPresentation } from '@/features/ticket/presentation';
import { TicketCard, TicketDetailsDialog } from '@/features/ticket/ticket-details';
import type { Ticket, TicketStatus } from '@/features/ticket/types';

type Filter = 'all' | 'overdue' | 'mine' | TicketStatus;

function filtersFor(isOperator: boolean): { value: Filter; label: string }[] {
  return [
    { value: 'all', label: 'Все' },
    ...(isOperator ? [{ value: 'mine' as const, label: 'Назначенные мне' }] : []),
    { value: 'overdue', label: 'Просроченные' },
    ...ticketStatuses.map((status) => ({ value: status, label: ticketStatusPresentation[status].filter })),
  ];
}

function matchesFilter(ticket: Ticket, filter: Filter, userId: string) {
  if (filter === 'all') return true;
  if (filter === 'mine') return ticket.assigneeId === userId && ticket.status !== 'Closed';
  if (filter === 'overdue') return ticket.isOverdue && (ticket.status === 'New' || ticket.status === 'InProgress');
  return ticket.status === filter;
}

type TicketsPageProps = { session: Session; onSignOut: () => void };
type WorkspaceHeaderProps = TicketsPageProps & { onActivity: () => void; onOpenTicket: (id: string) => void };

function WorkspaceHeader({ session, onSignOut, onActivity, onOpenTicket }: WorkspaceHeaderProps) {
  const { username, role } = session.user;

  return (
    <Box component="header" sx={{ bgcolor: 'background.paper', borderBottom: 1, borderColor: 'divider' }}>
      <Container maxWidth="lg">
        <Stack direction="row" spacing={2} sx={{ minHeight: 68, alignItems: 'center', justifyContent: 'space-between' }}>
          <Stack direction="row" spacing={1.25} sx={{ alignItems: 'center' }}>
            <Box sx={{ display: 'grid', placeItems: 'center', width: 36, height: 36, borderRadius: 1.5, bgcolor: 'primary.main', color: 'primary.contrastText' }}>
              <SupportAgentRounded fontSize="small" />
            </Box>
            <Typography component="span" sx={{ fontWeight: 800, letterSpacing: '-0.025em', fontSize: '1.14rem' }}>IntraNova</Typography>
          </Stack>
          <Stack direction="row" spacing={{ xs: 0.75, sm: 1.5 }} sx={{ minWidth: 0, alignItems: 'center' }}>
            <NotificationBell accessToken={session.accessToken} onActivity={onActivity} onOpenTicket={onOpenTicket} />
            <Avatar aria-hidden="true" sx={(theme) => ({ width: 34, height: 34, flexShrink: 0, bgcolor: alpha(theme.palette.primary.main, 0.14), color: 'primary.main', fontWeight: 700, fontSize: '0.8rem' })}>
              {username.trim().slice(0, 2).toUpperCase()}
            </Avatar>
            <Box sx={{ display: { xs: 'none', sm: 'block' }, minWidth: 0, maxWidth: 200 }}>
              <Typography variant="body2" noWrap sx={{ fontWeight: 700 }}>{username}</Typography>
              <Typography variant="caption" color="text.secondary" sx={{ display: 'block', lineHeight: 1.1 }}>{role === 'Operator' ? 'Оператор' : 'Сотрудник'}</Typography>
            </Box>
            <Button onClick={onSignOut} startIcon={<LogoutRounded />} color="inherit" size="small" sx={{ flexShrink: 0 }}>
              Выйти
            </Button>
          </Stack>
        </Stack>
      </Container>
    </Box>
  );
}

function TicketOverview({ tickets }: { tickets: Ticket[] | null }) {
  const counts: Record<TicketStatus | 'overdue', number> = { New: 0, InProgress: 0, Resolved: 0, Closed: 0, overdue: 0 };
  for (const ticket of tickets ?? []) {
    counts[ticket.status] += 1;
    if (ticket.isOverdue && (ticket.status === 'New' || ticket.status === 'InProgress')) counts.overdue += 1;
  }
  const tiles = [
    ...ticketStatuses.map((status) => ({ key: status, ...ticketStatusPresentation[status] })),
    { key: 'overdue' as const, filter: 'Просрочено', color: 'error' as const, icon: WarningAmberRounded },
  ];

  return (
    <Box component="section" aria-label="Заявки по статусам" sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(3, minmax(0, 1fr))', md: 'repeat(5, minmax(0, 1fr))' }, gap: { xs: 1, sm: 2 } }}>
      {tiles.map(({ key: status, filter, color, icon: Icon }) => {
        return (
          <Paper key={status} variant="outlined" sx={{ p: { xs: 1.25, sm: 2 }, borderRadius: 2, minWidth: 0 }}>
            <Stack spacing={{ xs: 0.75, sm: 1.5 }} direction={{ xs: 'column', sm: 'row' }} sx={{ alignItems: { xs: 'flex-start', sm: 'center' } }}>
              <Box sx={(theme) => ({ width: { xs: 30, sm: 43 }, height: { xs: 30, sm: 43 }, flexShrink: 0, display: 'grid', placeItems: 'center', borderRadius: 1.5, color: theme.palette[color].main, bgcolor: alpha(theme.palette[color].main, 0.11) })}>
                <Icon fontSize="small" />
              </Box>
              <Box>
                <Typography sx={{ fontWeight: 800, lineHeight: 1.15, fontSize: { xs: '1.2rem', sm: '1.4rem' }, fontVariantNumeric: 'tabular-nums' }}>{tickets ? counts[status] : '—'}</Typography>
                <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 600 }}>{filter}</Typography>
              </Box>
            </Stack>
          </Paper>
        );
      })}
    </Box>
  );
}

export function TicketsPage({ session, onSignOut }: TicketsPageProps) {
  const { tickets, loading, listError, refresh, pendingChange, save, feedback } = useTickets(session.accessToken, onSignOut);
  const [filter, setFilter] = useState<Filter>('all');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const isOperator = session.user.role === 'Operator';
  const filters = filtersFor(isOperator);
  const visibleTickets = tickets?.filter((ticket) => matchesFilter(ticket, filter, session.user.id));
  const openTicket = useCallback((id: string) => setSelectedId(id), []);
  const refreshQuietly = useCallback(() => void refresh(), [refresh]);
  const selectedTicket = tickets?.find((ticket) => ticket.id === selectedId) ?? null;
  const pendingId = pendingChange?.type === 'create' ? undefined : pendingChange?.id;

  return (
    <>
      <WorkspaceHeader session={session} onSignOut={onSignOut} onActivity={refreshQuietly} onOpenTicket={openTicket} />
      <Container component="main" maxWidth="lg" sx={{ py: { xs: 2.5, md: 4 } }}>
        <Stack spacing={{ xs: 2, md: 3 }}>
          <Box sx={{ position: 'relative', isolation: 'isolate', overflow: 'hidden', borderRadius: 3, px: { xs: 2.5, md: 4 }, py: { xs: 3, md: 4 }, color: '#FFFFFF', background: 'linear-gradient(113deg, #103834 1%, #12524B 63%, #13685D 100%)' }}>
            <Box aria-hidden="true" sx={{ position: 'absolute', zIndex: -1, right: { sm: 0, md: 40 }, top: '50%', width: { sm: 230, md: 290 }, aspectRatio: '1', transform: 'translateY(-50%)', display: { xs: 'none', sm: 'grid' }, placeItems: 'center', color: 'rgba(236, 255, 247, .65)', background: 'repeating-radial-gradient(circle, transparent 0 27px, rgba(207, 249, 233, .15) 28px 29px, transparent 30px 40px)' }}>
              <ForumOutlined sx={{ fontSize: { sm: 46, md: 60 } }} />
            </Box>
            <Stack spacing={0.75} sx={{ maxWidth: { xs: 520, sm: '65%' }, alignItems: 'flex-start' }}>
              <Typography variant="overline" sx={{ color: '#BDEDE2', letterSpacing: '0.13em', lineHeight: 1.5 }}>Служба поддержки</Typography>
              <Typography component="h1" variant="h4" sx={{ fontWeight: 800, letterSpacing: '-0.035em' }}>{isOperator ? 'Очередь заявок' : 'Мои заявки'}</Typography>
              <Typography variant="body2" sx={{ color: '#DCF1EC', maxWidth: 470 }}>{isOperator ? 'Берите новые заявки в работу или назначайте коллегам, следите за сроками и отмечайте решённые.' : 'Сообщайте о проблемах, следите за сроками и подтверждайте решение.'}</Typography>
            </Stack>
          </Box>

          <TicketOverview tickets={tickets} />

          <Box sx={{ display: 'grid', gridTemplateColumns: isOperator ? 'minmax(0, 1fr)' : { xs: 'minmax(0, 1fr)', md: 'minmax(270px, 340px) minmax(0, 1fr)' }, alignItems: 'start', gap: { xs: 2, md: 3 } }}>
            {!isOperator && (
              <CreateTicketForm
                saving={pendingChange?.type === 'create'}
                feedback={feedback?.scope === 'form' ? feedback : null}
                onCreate={async (values) => {
                  const created = await save({ type: 'create', values });
                  if (created) setFilter('all');
                  return created;
                }}
              />
            )}

            <Paper component="section" aria-labelledby="tickets-list-heading" variant="outlined" sx={{ p: { xs: 2, sm: 2.5, md: 3 }, borderRadius: 2.5, minWidth: 0 }}>
              <Stack spacing={2}>
                <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'flex-start', justifyContent: 'space-between', flexWrap: 'wrap' }}>
                  <Box>
                    <Typography component="h2" variant="h6" id="tickets-list-heading" sx={{ fontWeight: 750 }}>{isOperator ? 'Все заявки' : 'История заявок'}</Typography>
                    <Typography variant="body2" color="text.secondary">{isOperator ? 'Заявки сотрудников: сначала новые по времени. Просроченные выделены красным.' : 'Новые по времени заявки отображаются первыми.'}</Typography>
                  </Box>
                  <Button size="small" variant="outlined" onClick={() => void refresh()} startIcon={<RefreshRounded />} loading={loading}>
                    Обновить
                  </Button>
                </Stack>

                <Stack role="group" aria-label="Фильтр по статусу" direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap' }}>
                  {filters.map(({ value, label }) => (
                    <Button key={value} size="small" aria-pressed={value === filter} variant={value === filter ? 'contained' : 'text'} disableElevation color={value === filter ? 'primary' : 'inherit'} onClick={() => setFilter(value)} sx={{ textTransform: 'none', fontWeight: 650 }}>{label}</Button>
                  ))}
                </Stack>

                {feedback?.scope === 'queue' && <Alert severity={feedback.severity} role={feedback.severity === 'success' ? 'status' : 'alert'}>{feedback.message}</Alert>}
                {listError && <Alert severity="error" action={<Button color="inherit" size="small" onClick={() => void refresh()}>Повторить</Button>}>{listError}</Alert>}

                <Box aria-busy={loading}>
                  {loading && tickets === null && (
                    <Stack spacing={1.5} role="status" aria-label="Загрузка заявок">
                      <Typography variant="body2" color="text.secondary">Загружаем заявки…</Typography>
                      {[1, 2].map((number) => <Skeleton key={number} aria-hidden="true" variant="rounded" height={86} />)}
                    </Stack>
                  )}
                  {visibleTickets?.length === 0 && !listError && (
                    <Stack spacing={1} sx={{ py: { xs: 3, sm: 4.5 }, px: 1, alignItems: 'center', textAlign: 'center', bgcolor: 'background.default', border: 1, borderStyle: 'dashed', borderColor: 'divider', borderRadius: 2 }}>
                      <InboxOutlined color="primary" sx={{ fontSize: 32 }} />
                      <Typography variant="subtitle1" sx={{ fontWeight: 700 }}>{filter !== 'all' ? 'Нет заявок с этим статусом' : isOperator ? 'Очередь пока пуста' : 'У вас пока нет заявок'}</Typography>
                      {filter !== 'all' ? <Button size="small" onClick={() => setFilter('all')}>Показать все заявки</Button> : <Typography variant="body2" color="text.secondary">{isOperator ? 'Здесь появятся новые обращения сотрудников.' : 'Создайте заявку, когда понадобится помощь.'}</Typography>}
                    </Stack>
                  )}
                  <Stack spacing={1.5}>
                    {visibleTickets?.map((ticket) => (
                      <TicketCard key={ticket.id} ticket={ticket} isOperator={isOperator} userId={session.user.id} pendingId={pendingId} onOpen={setSelectedId} onAction={(id, type) => void save({ id, type })} />
                    ))}
                  </Stack>
                </Box>
              </Stack>
            </Paper>
          </Box>
        </Stack>
      </Container>
      <TicketDetailsDialog
        ticket={selectedTicket}
        userId={session.user.id}
        isOperator={isOperator}
        accessToken={session.accessToken}
        pending={pendingChange !== null && pendingChange.type !== 'create' && pendingChange.id === selectedId}
        onChange={save}
        onClose={() => setSelectedId(null)}
      />
    </>
  );
}

export function TicketsRoute() {
  const { session, signOut } = useSession();
  return session ? (
    <TicketsPage key={session.user.id} session={session} onSignOut={signOut} />
  ) : (
    <Navigate to="/login" replace />
  );
}
