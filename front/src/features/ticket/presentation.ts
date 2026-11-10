import AddTaskRounded from '@mui/icons-material/AddTaskRounded';
import CheckCircleOutlineRounded from '@mui/icons-material/CheckCircleOutlineRounded';
import HourglassTopRounded from '@mui/icons-material/HourglassTopRounded';
import type { TicketStatus } from './types';

export const ticketStatuses = ['New', 'InProgress', 'Resolved'] as const;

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
} as const satisfies Record<
  TicketStatus,
  {
    label: string;
    filter: string;
    color: 'info' | 'warning' | 'success';
    icon: typeof AddTaskRounded;
  }
>;
