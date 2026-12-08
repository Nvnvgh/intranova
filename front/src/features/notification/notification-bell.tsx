import { useCallback, useEffect, useRef, useState } from 'react';
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import NotificationsNoneRounded from '@mui/icons-material/NotificationsNoneRounded';
import Badge from '@mui/material/Badge';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import IconButton from '@mui/material/IconButton';
import ListItemButton from '@mui/material/ListItemButton';
import ListItemText from '@mui/material/ListItemText';
import Popover from '@mui/material/Popover';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { apiClient } from '@/lib/api-client';

type NotificationItem = {
  id: string;
  kind: string;
  ticketId: string;
  message: string;
  createdAt: string;
  isRead: boolean;
};

type NotificationFeed = { items: NotificationItem[]; unreadCount: number };

// SignalR pushes new notifications immediately; polling only covers a lost connection.
const pollInterval = 60_000;
const hubPath = `${import.meta.env.VITE_HUB_URL?.trim() || ''}/hubs/notifications`;
const timeFormatter = new Intl.DateTimeFormat('ru-RU', { dateStyle: 'short', timeStyle: 'short' });

function headers(accessToken: string) {
  return { headers: { Authorization: `Bearer ${accessToken}` } };
}

type NotificationBellProps = {
  accessToken: string;
  /** Called when the feed shows that tickets changed, so the list can refresh. */
  onActivity?: () => void;
  onOpenTicket?: (ticketId: string) => void;
};

export function NotificationBell({ accessToken, onActivity, onOpenTicket }: NotificationBellProps) {
  const [feed, setFeed] = useState<NotificationFeed>({ items: [], unreadCount: 0 });
  const [anchor, setAnchor] = useState<HTMLElement | null>(null);
  const latestId = useRef<string | undefined>(undefined);
  const activity = useRef(onActivity);
  useEffect(() => {
    activity.current = onActivity;
  }, [onActivity]);

  const load = useCallback(async () => {
    try {
      const next = await apiClient.read<NotificationFeed>('/notifications', undefined, headers(accessToken));
      const newest = next.items[0]?.id;
      if (latestId.current !== undefined && newest !== latestId.current) activity.current?.();
      latestId.current = newest ?? '';
      setFeed(next);
    } catch {
      // Notifications are auxiliary: the ticket workspace keeps working without them.
    }
  }, [accessToken]);

  useEffect(() => {
    void load();
    const timer = window.setInterval(() => void load(), pollInterval);
    return () => window.clearInterval(timer);
  }, [load]);

  const [live, setLive] = useState(false);
  useEffect(() => {
    const connection = new HubConnectionBuilder()
      .withUrl(hubPath, { accessTokenFactory: () => accessToken })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    connection.on('notification', () => void load());
    connection.onreconnected(() => {
      setLive(true);
      void load();
    });
    connection.onreconnecting(() => setLive(false));
    connection.onclose(() => setLive(false));
    connection
      .start()
      .then(() => setLive(connection.state === HubConnectionState.Connected))
      .catch(() => setLive(false));
    return () => {
      void connection.stop();
    };
  }, [accessToken, load]);

  async function markAllRead() {
    await apiClient.create('/notifications/read-all', undefined, headers(accessToken)).catch(() => undefined);
    void load();
  }

  async function open(item: NotificationItem) {
    setAnchor(null);
    onOpenTicket?.(item.ticketId);
    if (!item.isRead) {
      await apiClient.create(`/notifications/${item.id}/read`, undefined, headers(accessToken)).catch(() => undefined);
      void load();
    }
  }

  return (
    <>
      <IconButton
        aria-label={`Уведомления: ${feed.unreadCount} непрочитанных`}
        title={live ? 'Уведомления приходят в реальном времени' : 'Нет соединения в реальном времени, уведомления обновляются раз в минуту'}
        onClick={(event) => setAnchor(event.currentTarget)}
      >
        <Badge color="error" badgeContent={feed.unreadCount} max={99}>
          <NotificationsNoneRounded />
        </Badge>
      </IconButton>
      <Popover
        open={anchor !== null}
        anchorEl={anchor}
        onClose={() => setAnchor(null)}
        anchorOrigin={{ vertical: 'bottom', horizontal: 'right' }}
        transformOrigin={{ vertical: 'top', horizontal: 'right' }}
      >
        <Box sx={{ width: 360, maxWidth: '90vw' }}>
          <Stack direction="row" sx={{ px: 2, py: 1.25, alignItems: 'center', justifyContent: 'space-between' }}>
            <Typography variant="subtitle2" sx={{ fontWeight: 700 }}>Уведомления</Typography>
            <Button size="small" disabled={feed.unreadCount === 0} onClick={() => void markAllRead()}>Прочитать все</Button>
          </Stack>
          <Box sx={{ maxHeight: 420, overflowY: 'auto' }}>
            {feed.items.length === 0 && (
              <Typography variant="body2" color="text.secondary" sx={{ px: 2, pb: 2 }}>Новых событий пока нет.</Typography>
            )}
            {feed.items.map((item) => (
              <ListItemButton key={item.id} onClick={() => void open(item)} sx={{ alignItems: 'flex-start', bgcolor: item.isRead ? undefined : 'action.hover' }}>
                <ListItemText
                  primary={item.message}
                  secondary={timeFormatter.format(new Date(item.createdAt))}
                  slotProps={{ primary: { variant: 'body2', sx: { fontWeight: item.isRead ? 400 : 650 } } }}
                />
              </ListItemButton>
            ))}
          </Box>
        </Box>
      </Popover>
    </>
  );
}
