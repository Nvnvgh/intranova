import { useEffect, useId, useState, type FormEvent } from 'react';
import ArrowForwardRounded from '@mui/icons-material/ArrowForwardRounded';
import CheckRounded from '@mui/icons-material/CheckRounded';
import ReplayRounded from '@mui/icons-material/ReplayRounded';
import ScheduleRounded from '@mui/icons-material/ScheduleRounded';
import SendRounded from '@mui/icons-material/SendRounded';
import WarningAmberRounded from '@mui/icons-material/WarningAmberRounded';
import { alpha } from '@mui/material/styles';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Divider from '@mui/material/Divider';
import MenuItem from '@mui/material/MenuItem';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { getApiError } from '@/lib/api-client';
import { ticketApi } from './api';
import type { TicketChange } from './hooks/tickets';
import {
  historyActionLabels,
  ticketPriorities,
  ticketPriorityPresentation,
  ticketStatusPresentation,
} from './presentation';
import type {
  OperatorAccount,
  Ticket,
  TicketAction,
  TicketComment,
  TicketHistoryEntry,
  TicketPriority,
  TicketStatus,
} from './types';

const dateFormatter = new Intl.DateTimeFormat('ru-RU', {
  dateStyle: 'medium',
  timeStyle: 'short',
});

function TicketTime({ value }: { value: string | null }) {
  if (!value) return '—';
  const parsed = new Date(value);
  if (Number.isNaN(parsed.valueOf())) return '—';
  return <time dateTime={value}>{dateFormatter.format(parsed)}</time>;
}

function describeAssignee(ticket: Ticket, userId: string) {
  if (!ticket.assigneeId) return 'Исполнитель не назначен';
  if (ticket.assigneeId === userId) return 'Назначена вам';
  return ticket.assigneeName ? `Исполнитель: ${ticket.assigneeName}` : 'Назначен оператор';
}

function TicketStatusPill({ status }: { status: TicketStatus }) {
  const { label, color, icon: Icon } = ticketStatusPresentation[status];
  return (
    <Chip
      size="small"
      icon={<Icon fontSize="small" />}
      label={label}
      sx={(theme) => ({
        bgcolor: alpha(theme.palette[color].main, 0.12),
        color: 'text.primary',
        fontWeight: 600,
        flexShrink: 0,
        '& .MuiChip-icon': { color: theme.palette[color].main },
      })}
    />
  );
}

function PriorityPill({ priority }: { priority: TicketPriority }) {
  const { label, color } = ticketPriorityPresentation[priority];
  return <Chip size="small" variant="outlined" color={color} label={label} sx={{ fontWeight: 600 }} />;
}

function DeadlineLabel({ ticket }: { ticket: Ticket }) {
  const open = ticket.status === 'New' || ticket.status === 'InProgress';
  if (ticket.isOverdue) {
    return (
      <Chip
        size="small"
        color="error"
        icon={<WarningAmberRounded fontSize="small" />}
        label={open ? 'Срок истёк' : 'Решена с опозданием'}
        sx={{ fontWeight: 600 }}
      />
    );
  }
  return (
    <Typography variant="caption" color="text.secondary" sx={{ display: 'inline-flex', alignItems: 'center', gap: 0.5 }}>
      <ScheduleRounded sx={{ fontSize: 15 }} aria-hidden="true" />
      {open ? 'Срок' : 'Срок был'}: <TicketTime value={ticket.dueAt} />
    </Typography>
  );
}

/** The single main action available on a ticket card for the current user. */
function primaryAction(ticket: Ticket, userId: string, isOperator: boolean): TicketAction | undefined {
  if (isOperator) {
    if (ticket.status === 'New') return 'take';
    if (ticket.status === 'InProgress' && ticket.assigneeId === userId) return 'resolve';
    return undefined;
  }
  return ticket.status === 'Resolved' && ticket.authorId === userId ? 'close' : undefined;
}

const actionLabels: Record<TicketAction, string> = {
  take: 'Взять в работу',
  resolve: 'Отметить решённой',
  close: 'Подтвердить решение',
  reopen: 'Переоткрыть',
};

type TicketCardProps = {
  ticket: Ticket;
  userId: string;
  isOperator: boolean;
  pendingId?: string;
  onOpen: (id: string) => void;
  onAction: (id: string, action: TicketAction) => void;
};

export function TicketCard({ ticket, userId, isOperator, pendingId, onOpen, onAction }: TicketCardProps) {
  const headingId = useId();
  const action = primaryAction(ticket, userId, isOperator);

  return (
    <Paper
      component="article"
      aria-labelledby={headingId}
      variant="outlined"
      sx={(theme) => ({
        p: { xs: 2, sm: 2.5 },
        borderRadius: 2,
        borderColor: ticket.isOverdue && ticket.status !== 'Closed' ? alpha(theme.palette.error.main, 0.5) : undefined,
      })}
    >
      <Stack spacing={1.25}>
        <Stack direction="row" useFlexGap spacing={1} sx={{ alignItems: 'flex-start', justifyContent: 'space-between', flexWrap: 'wrap' }}>
          <Typography id={headingId} component="h3" variant="subtitle1" sx={{ fontWeight: 750, overflowWrap: 'anywhere', flex: '1 1 12rem', lineHeight: 1.4 }}>
            {ticket.title}
          </Typography>
          <Stack direction="row" spacing={0.75}>
            <PriorityPill priority={ticket.priority} />
            <TicketStatusPill status={ticket.status} />
          </Stack>
        </Stack>
        <Typography
          variant="body2"
          color="text.secondary"
          sx={{ overflow: 'hidden', overflowWrap: 'anywhere', whiteSpace: 'pre-wrap', display: '-webkit-box', WebkitLineClamp: 2, WebkitBoxOrient: 'vertical' }}
        >
          {ticket.description}
        </Typography>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
          <Typography variant="caption" color="text.secondary">
            {isOperator && ticket.authorName ? `${ticket.authorName} · ` : ''}Создана <TicketTime value={ticket.createdAt} />
          </Typography>
          <Typography aria-hidden="true" variant="caption" color="text.secondary">·</Typography>
          <Typography variant="caption" color="text.secondary">{describeAssignee(ticket, userId)}</Typography>
          <Typography aria-hidden="true" variant="caption" color="text.secondary">·</Typography>
          <DeadlineLabel ticket={ticket} />
        </Stack>
        <Stack direction="row" spacing={1} useFlexGap sx={{ justifyContent: 'flex-end', flexWrap: 'wrap', pt: 0.25 }}>
          <Button size="small" endIcon={<ArrowForwardRounded />} onClick={() => onOpen(ticket.id)}>
            Подробнее
          </Button>
          {action && (
            <Button
              size="small"
              variant={action === 'take' ? 'contained' : 'outlined'}
              startIcon={action === 'take' ? undefined : <CheckRounded />}
              disableElevation
              disabled={pendingId !== undefined && pendingId !== ticket.id}
              loading={pendingId === ticket.id}
              onClick={() => onAction(ticket.id, action)}
            >
              {actionLabels[action]}
            </Button>
          )}
        </Stack>
      </Stack>
    </Paper>
  );
}

function useTicketActivity(accessToken: string, ticket: Ticket | null) {
  const [history, setHistory] = useState<TicketHistoryEntry[]>([]);
  const [comments, setComments] = useState<TicketComment[]>([]);
  const [error, setError] = useState<string | null>(null);
  const ticketId = ticket?.id;
  const version = ticket?.updatedAt;

  useEffect(() => {
    if (!ticketId) return;
    const controller = new AbortController();
    Promise.all([
      ticketApi.history(accessToken, ticketId, controller.signal),
      ticketApi.comments(accessToken, ticketId, controller.signal),
    ])
      .then(([loadedHistory, loadedComments]) => {
        setHistory(loadedHistory);
        setComments(loadedComments);
        setError(null);
      })
      .catch((reason: unknown) => {
        if (!controller.signal.aborted) setError(getApiError(reason, 'Не удалось загрузить историю заявки.'));
      });
    return () => controller.abort();
  }, [accessToken, ticketId, version]);

  return { history, comments, setComments, error };
}

function useOperators(accessToken: string, enabled: boolean) {
  const [operators, setOperators] = useState<OperatorAccount[]>([]);
  useEffect(() => {
    if (!enabled) return;
    const controller = new AbortController();
    ticketApi.operators(accessToken, controller.signal).then(setOperators).catch(() => setOperators([]));
    return () => controller.abort();
  }, [accessToken, enabled]);
  return operators;
}

type TicketDetailsDialogProps = {
  ticket: Ticket | null;
  userId: string;
  isOperator: boolean;
  accessToken: string;
  pending: boolean;
  onChange: (change: TicketChange) => Promise<boolean>;
  onClose: () => void;
};

export function TicketDetailsDialog({ ticket, userId, isOperator, accessToken, pending, onChange, onClose }: TicketDetailsDialogProps) {
  const headingId = useId();
  const { history, comments, setComments, error } = useTicketActivity(accessToken, ticket);
  const operators = useOperators(accessToken, isOperator && ticket !== null);
  const [comment, setComment] = useState('');
  const [commentError, setCommentError] = useState<string | null>(null);
  const [sending, setSending] = useState(false);

  const isOpen = ticket?.status === 'New' || ticket?.status === 'InProgress';
  const isAuthor = ticket?.authorId === userId;
  const canComment = ticket !== null && ticket.status !== 'Closed';

  async function submitComment(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!ticket || sending || !comment.trim()) return;
    setSending(true);
    setCommentError(null);
    try {
      const created = await ticketApi.addComment(accessToken, ticket.id, comment.trim());
      setComments((current) => [...current, created]);
      setComment('');
    } catch (reason) {
      setCommentError(getApiError(reason, 'Не удалось отправить комментарий.'));
    } finally {
      setSending(false);
    }
  }

  return (
    <Dialog fullWidth maxWidth="md" open={ticket !== null} onClose={onClose} aria-labelledby={headingId}>
      {ticket && (
        <>
          <DialogTitle id={headingId} sx={{ overflowWrap: 'anywhere', fontWeight: 750 }}>{ticket.title}</DialogTitle>
          <DialogContent dividers>
            <Stack spacing={2.5}>
              <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                <TicketStatusPill status={ticket.status} />
                <PriorityPill priority={ticket.priority} />
                <DeadlineLabel ticket={ticket} />
              </Stack>
              <Box component="section" aria-label="Описание">
                <Typography variant="overline" color="text.secondary">Описание</Typography>
                <Typography variant="body2" sx={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{ticket.description}</Typography>
              </Box>
              <Box component="dl" sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(3, minmax(0, 1fr))' }, columnGap: 3, rowGap: 2, m: 0 }}>
                {[
                  { label: 'Автор', value: ticket.authorName ?? '—' },
                  { label: 'Исполнитель', value: ticket.assigneeName ?? (ticket.assigneeId ? 'Оператор' : 'Не назначен') },
                  { label: 'Номер заявки', value: ticket.id.slice(0, 8) },
                  { label: 'Создана', value: <TicketTime value={ticket.createdAt} /> },
                  { label: 'Срок решения', value: <TicketTime value={ticket.dueAt} /> },
                  { label: 'Решена', value: <TicketTime value={ticket.resolvedAt} /> },
                ].map(({ label, value }) => (
                  <Box key={label}>
                    <Typography component="dt" variant="caption" color="text.secondary">{label}</Typography>
                    <Typography component="dd" variant="body2" sx={{ m: 0, overflowWrap: 'anywhere' }}>{value}</Typography>
                  </Box>
                ))}
              </Box>

              {isOperator && isOpen && (
                <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
                  <TextField
                    select
                    size="small"
                    label="Назначить исполнителя"
                    value={ticket.assigneeId ?? ''}
                    disabled={pending || operators.length === 0}
                    sx={{ flex: 1 }}
                    onChange={(event) => void onChange({ type: 'assign', id: ticket.id, assigneeId: event.target.value })}
                  >
                    {operators.map((account) => (
                      <MenuItem key={account.id} value={account.id}>
                        {account.username}{account.id === userId ? ' (вы)' : ''}
                      </MenuItem>
                    ))}
                  </TextField>
                  <TextField
                    select
                    size="small"
                    label="Приоритет и срок"
                    value={ticket.priority}
                    disabled={pending}
                    sx={{ flex: 1 }}
                    onChange={(event) => void onChange({ type: 'deadline', id: ticket.id, priority: event.target.value as TicketPriority })}
                  >
                    {ticketPriorities.map((value) => (
                      <MenuItem key={value} value={value}>
                        {ticketPriorityPresentation[value].label} — {ticketPriorityPresentation[value].sla}
                      </MenuItem>
                    ))}
                  </TextField>
                </Stack>
              )}

              {error && <Alert severity="error">{error}</Alert>}

              <Box component="section" aria-label="Комментарии">
                <Typography variant="overline" color="text.secondary">Комментарии</Typography>
                <Stack spacing={1} sx={{ mt: 0.5 }}>
                  {comments.length === 0 && <Typography variant="body2" color="text.secondary">Комментариев пока нет.</Typography>}
                  {comments.map((item) => (
                    <Paper key={item.id} variant="outlined" sx={{ p: 1.25, borderRadius: 1.5, bgcolor: item.authorRole === 'Operator' ? 'action.hover' : undefined }}>
                      <Typography variant="caption" color="text.secondary">
                        {item.authorName}{item.authorRole === 'Operator' ? ' (оператор)' : ''} · <TicketTime value={item.createdAt} />
                      </Typography>
                      <Typography variant="body2" sx={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{item.body}</Typography>
                    </Paper>
                  ))}
                  {canComment && (
                    <Stack component="form" direction="row" spacing={1} onSubmit={submitComment} sx={{ alignItems: 'flex-start' }}>
                      <TextField
                        size="small"
                        fullWidth
                        multiline
                        maxRows={5}
                        label="Новый комментарий"
                        value={comment}
                        disabled={sending}
                        slotProps={{ htmlInput: { maxLength: 2000 } }}
                        onChange={(event) => setComment(event.target.value)}
                      />
                      <Button type="submit" variant="outlined" loading={sending} disabled={!comment.trim()} aria-label="Отправить комментарий">
                        <SendRounded fontSize="small" />
                      </Button>
                    </Stack>
                  )}
                  {commentError && <Alert severity="error">{commentError}</Alert>}
                </Stack>
              </Box>

              <Divider />
              <Box component="section" aria-label="История">
                <Typography variant="overline" color="text.secondary">История изменений</Typography>
                <Stack component="ol" spacing={0.75} sx={{ m: 0, pl: 2.5 }}>
                  {history.map((entry) => (
                    <Typography component="li" key={entry.id} variant="body2">
                      <TicketTime value={entry.createdAt} /> — {historyActionLabels[entry.action] ?? entry.action}
                      {entry.actorName ? ` (${entry.actorName})` : ''}
                      {entry.action === 'Assign' && entry.assigneeName ? `: ${entry.assigneeName}` : ''}
                      {entry.note ? ` · ${entry.note}` : ''}
                    </Typography>
                  ))}
                </Stack>
              </Box>
            </Stack>
          </DialogContent>
          <DialogActions>
            {isAuthor && ticket.status === 'Resolved' && (
              <>
                <Button startIcon={<ReplayRounded />} disabled={pending} onClick={() => void onChange({ type: 'reopen', id: ticket.id })}>
                  Переоткрыть
                </Button>
                <Button variant="contained" disableElevation startIcon={<CheckRounded />} loading={pending} onClick={() => void onChange({ type: 'close', id: ticket.id })}>
                  Подтвердить решение
                </Button>
              </>
            )}
            {isOperator && ticket.status === 'InProgress' && ticket.assigneeId === userId && (
              <Button variant="contained" disableElevation startIcon={<CheckRounded />} loading={pending} onClick={() => void onChange({ type: 'resolve', id: ticket.id })}>
                Отметить решённой
              </Button>
            )}
            <Button onClick={onClose}>Закрыть</Button>
          </DialogActions>
        </>
      )}
    </Dialog>
  );
}
