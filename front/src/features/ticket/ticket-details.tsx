import { useId } from 'react';
import ArrowForwardRounded from '@mui/icons-material/ArrowForwardRounded';
import CheckRounded from '@mui/icons-material/CheckRounded';
import { alpha } from '@mui/material/styles';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { ticketStatusPresentation } from './presentation';
import type { Ticket, TicketAction, TicketStatus } from './types';

const dateFormatter = new Intl.DateTimeFormat('ru-RU', {
  dateStyle: 'medium',
  timeStyle: 'short',
});

function TicketTime({ value }: { value: string }) {
  const parsed = new Date(value);
  if (Number.isNaN(parsed.valueOf())) return '—';
  return <time dateTime={value}>{dateFormatter.format(parsed)}</time>;
}

function describeAssignee(ticket: Ticket, userId: string) {
  if (!ticket.assigneeId) return 'Исполнитель не назначен';
  return ticket.assigneeId === userId ? 'Назначена вам' : 'Назначен оператор';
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

type TicketCardProps = {
  ticket: Ticket;
  userId: string;
  isOperator: boolean;
  pendingId?: string;
  onOpen: (id: string) => void;
  onAction: (id: string, action: TicketAction) => void;
};

export function TicketCard({
  ticket,
  userId,
  isOperator,
  pendingId,
  onOpen,
  onAction,
}: TicketCardProps) {
  const headingId = useId();
  const action = !isOperator
    ? undefined
    : ticket.status === 'New'
      ? 'take'
      : ticket.status === 'InProgress' && ticket.assigneeId === userId
        ? 'resolve'
        : undefined;

  return (
    <Paper component="article" aria-labelledby={headingId} variant="outlined" sx={{ p: { xs: 2, sm: 2.5 }, borderRadius: 2 }}>
      <Stack spacing={1.25}>
        <Stack direction="row" useFlexGap spacing={1} sx={{ alignItems: 'flex-start', justifyContent: 'space-between', flexWrap: 'wrap' }}>
          <Typography id={headingId} component="h3" variant="subtitle1" sx={{ fontWeight: 750, overflowWrap: 'anywhere', flex: '1 1 12rem', lineHeight: 1.4 }}>
            {ticket.title}
          </Typography>
          <TicketStatusPill status={ticket.status} />
        </Stack>
        <Typography
          variant="body2"
          color="text.secondary"
          sx={{
            overflow: 'hidden',
            overflowWrap: 'anywhere',
            whiteSpace: 'pre-wrap',
            display: '-webkit-box',
            WebkitLineClamp: 2,
            WebkitBoxOrient: 'vertical',
          }}
        >
          {ticket.description}
        </Typography>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
          <Typography variant="caption" color="text.secondary">
            Создана <TicketTime value={ticket.createdAt} />
          </Typography>
          <Typography aria-hidden="true" variant="caption" color="text.secondary">·</Typography>
          <Typography variant="caption" color="text.secondary">{describeAssignee(ticket, userId)}</Typography>
        </Stack>
        <Stack direction="row" spacing={1} useFlexGap sx={{ justifyContent: 'flex-end', flexWrap: 'wrap', pt: 0.25 }}>
          <Button size="small" endIcon={<ArrowForwardRounded />} onClick={() => onOpen(ticket.id)}>
            Подробнее
          </Button>
          {action && (
            <Button
              size="small"
              variant={action === 'take' ? 'contained' : 'outlined'}
              startIcon={action === 'resolve' ? <CheckRounded /> : undefined}
              disableElevation
              disabled={pendingId !== undefined && pendingId !== ticket.id}
              loading={pendingId === ticket.id}
              onClick={() => onAction(ticket.id, action)}
            >
              {action === 'take' ? 'Взять в работу' : 'Отметить решённой'}
            </Button>
          )}
        </Stack>
      </Stack>
    </Paper>
  );
}

export function TicketDetailsDialog({
  ticket,
  userId,
  onClose,
}: {
  ticket: Ticket | null;
  userId: string;
  onClose: () => void;
}) {
  const headingId = useId();

  return (
    <Dialog fullWidth maxWidth="sm" open={ticket !== null} onClose={onClose} aria-labelledby={headingId}>
      {ticket && (
        <>
          <DialogTitle id={headingId} sx={{ overflowWrap: 'anywhere', fontWeight: 750 }}>{ticket.title}</DialogTitle>
          <DialogContent dividers>
            <Stack spacing={2.5} sx={{ alignItems: 'flex-start' }}>
              <TicketStatusPill status={ticket.status} />
              <Box component="section" aria-label="Описание" sx={{ minWidth: 0, width: '100%' }}>
                <Typography variant="overline" color="text.secondary">Описание</Typography>
                <Typography variant="body2" sx={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{ticket.description}</Typography>
              </Box>
              <Box component="dl" sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(2, minmax(0, 1fr))' }, columnGap: 3, rowGap: 2, m: 0, width: '100%' }}>
                {[
                  { label: 'Создана', value: <TicketTime value={ticket.createdAt} /> },
                  { label: 'Обновлена', value: <TicketTime value={ticket.updatedAt} /> },
                  { label: 'Исполнитель', value: describeAssignee(ticket, userId) },
                  { label: 'Номер заявки', value: ticket.id },
                ].map(({ label, value }) => (
                  <Box key={label}>
                    <Typography component="dt" variant="caption" color="text.secondary">{label}</Typography>
                    <Typography component="dd" variant="body2" sx={{ m: 0, overflowWrap: 'anywhere' }}>{value}</Typography>
                  </Box>
                ))}
              </Box>
            </Stack>
          </DialogContent>
          <DialogActions><Button onClick={onClose}>Закрыть</Button></DialogActions>
        </>
      )}
    </Dialog>
  );
}
