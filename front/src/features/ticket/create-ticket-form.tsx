import { useId, useRef, useState, type FormEvent } from 'react';
import AddRounded from '@mui/icons-material/AddRounded';
import SendRounded from '@mui/icons-material/SendRounded';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import MenuItem from '@mui/material/MenuItem';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { alpha } from '@mui/material/styles';
import type { TicketFeedback } from './hooks/tickets';
import { ticketPriorities, ticketPriorityPresentation } from './presentation';
import type { TicketPriority, TicketWritable } from './types';

const titleLimit = 160;
const descriptionLimit = 4000;

type CreateTicketFormProps = {
  onCreate: (values: TicketWritable) => Promise<boolean>;
  saving: boolean;
  feedback: TicketFeedback | null;
};

export function CreateTicketForm({ onCreate, saving, feedback }: CreateTicketFormProps) {
  const headingId = useId();
  const titleInput = useRef<HTMLInputElement>(null);
  const descriptionInput = useRef<HTMLTextAreaElement>(null);
  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [priority, setPriority] = useState<TicketPriority>('Normal');
  const [attempted, setAttempted] = useState(false);

  const titleError = !title.trim()
    ? 'Введите тему заявки.'
    : title.length > titleLimit
      ? `Тема должна содержать не более ${titleLimit} символов.`
      : undefined;
  const descriptionError = !description.trim()
    ? 'Опишите проблему.'
    : description.length > descriptionLimit
      ? `Описание должно содержать не более ${descriptionLimit} символов.`
      : undefined;

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (saving) return;
    setAttempted(true);
    if (titleError) {
      titleInput.current?.focus();
      return;
    }
    if (descriptionError) {
      descriptionInput.current?.focus();
      return;
    }
    if (await onCreate({ title: title.trim(), description: description.trim(), priority })) {
      setTitle('');
      setDescription('');
      setPriority('Normal');
      setAttempted(false);
    }
  }

  return (
    <Paper component="section" aria-labelledby={headingId} variant="outlined" sx={{ p: { xs: 2, sm: 3 }, borderRadius: 2.5, alignSelf: 'start' }}>
      <Stack spacing={2.25}>
        <Stack spacing={1.25}>
          <Box sx={(theme) => ({ display: 'grid', placeItems: 'center', width: 40, height: 40, borderRadius: 2, color: 'primary.main', bgcolor: alpha(theme.palette.primary.main, 0.11) })}>
            <AddRounded />
          </Box>
          <Box>
            <Typography component="h2" variant="h6" id={headingId} sx={{ fontWeight: 750 }}>Новая заявка</Typography>
            <Typography variant="body2" color="text.secondary">Расскажите, что не получается и в какой момент возникла проблема.</Typography>
          </Box>
        </Stack>
        <Box component="form" noValidate onSubmit={handleSubmit} aria-busy={saving}>
          <Stack spacing={2}>
            <TextField
              required
              fullWidth
              label="Тема"
              name="title"
              size="small"
              value={title}
              inputRef={titleInput}
              disabled={saving}
              error={attempted && Boolean(titleError)}
              helperText={(attempted && titleError) || `${title.length} / ${titleLimit}`}
              slotProps={{ htmlInput: { maxLength: titleLimit } }}
              onChange={(event) => setTitle(event.target.value)}
            />
            <TextField
              required
              fullWidth
              multiline
              minRows={4}
              maxRows={9}
              label="Описание"
              name="description"
              size="small"
              value={description}
              inputRef={descriptionInput}
              disabled={saving}
              error={attempted && Boolean(descriptionError)}
              helperText={(attempted && descriptionError) || `${description.length} / ${descriptionLimit}`}
              slotProps={{ htmlInput: { maxLength: descriptionLimit } }}
              onChange={(event) => setDescription(event.target.value)}
            />
            <TextField
              select
              fullWidth
              label="Приоритет"
              name="priority"
              size="small"
              value={priority}
              disabled={saving}
              helperText={`Срок решения: ${ticketPriorityPresentation[priority].sla}`}
              onChange={(event) => setPriority(event.target.value as TicketPriority)}
            >
              {ticketPriorities.map((value) => (
                <MenuItem key={value} value={value}>{ticketPriorityPresentation[value].label}</MenuItem>
              ))}
            </TextField>
            {feedback && (
              <Alert severity={feedback.severity} role={feedback.severity === 'success' ? 'status' : 'alert'}>{feedback.message}</Alert>
            )}
            <Button type="submit" variant="contained" disableElevation loading={saving} startIcon={<SendRounded fontSize="small" />}>
              Создать заявку
            </Button>
          </Stack>
        </Box>
      </Stack>
    </Paper>
  );
}
