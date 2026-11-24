import AddTaskRounded from '@mui/icons-material/AddTaskRounded';
import CheckCircleOutlineRounded from '@mui/icons-material/CheckCircleOutlineRounded';
import HourglassTopRounded from '@mui/icons-material/HourglassTopRounded';
import LockOutlined from '@mui/icons-material/LockOutlined';
import type { TicketPriority, TicketStatus } from './types';

export const ticketStatuses = ['New', 'InProgress', 'Resolved', 'Closed'] as const;
export const ticketPriorities = ['Low', 'Normal', 'High', 'Critical'] as const;

export const ticketStatusPresentation = {
  New: { label: 'Новая', filter: 'Новые', color: 'info', icon: AddTaskRounded },
  InProgress: {
    label: 'В работе',
    filter: 'В работе',
    color: 'warning',
    icon: HourglassTopRounded,
  },
  Resolved: {
    label: 'Решена',
    filter: 'Решённые',
    color: 'success',
    icon: CheckCircleOutlineRounded,
  },
  Closed: {
    label: 'Закрыта',
    filter: 'Закрытые',
    color: 'secondary',
    icon: LockOutlined,
  },
} as const satisfies Record<
  TicketStatus,
  {
    label: string;
    filter: string;
    color: 'info' | 'warning' | 'success' | 'secondary';
    icon: typeof AddTaskRounded;
  }
>;

export const ticketPriorityPresentation = {
  Low: { label: 'Низкий', sla: '5 дней', color: 'default' },
  Normal: { label: 'Обычный', sla: '3 дня', color: 'info' },
  High: { label: 'Высокий', sla: '1 день', color: 'warning' },
  Critical: { label: 'Критический', sla: '4 часа', color: 'error' },
} as const satisfies Record<
  TicketPriority,
  { label: string; sla: string; color: 'default' | 'info' | 'warning' | 'error' }
>;

export const historyActionLabels = {
  Create: 'Создана',
  Take: 'Взята в работу',
  Assign: 'Назначен исполнитель',
  Resolve: 'Решена',
  Reopen: 'Переоткрыта автором',
  Close: 'Закрыта автором',
  Deadline: 'Изменён приоритет и срок',
} as const;
