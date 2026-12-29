"""For transformers and everything built on its Trainer: Trainer(..., callbacks=[FinishbellCallback()])"""
import os
from transformers import TrainerCallback
from . import Job


class FinishbellCallback(TrainerCallback):
    def __init__(self, title=None):
        self.title, self.job, self.numbers = title, None, {}

    def on_train_begin(self, args, state, control, **k):
        if state.is_world_process_zero:
            name = os.path.basename(os.path.normpath(args.output_dir)) if args.output_dir else ""
            self.job = Job(self.title or (name if name not in ("", ".", "trainer_output") else "Training"))

    def on_step_end(self, args, state, control, **k):
        self._show(state)

    def on_log(self, args, state, control, logs=None, **k):
        logs = logs or {}
        for key in ("loss", "eval_loss"):
            if key in logs:
                self.numbers[key] = logs[key]
        self._show(state)

    def _show(self, state):
        if self.job and state.max_steps > 0:
            self.job.update(state.global_step / state.max_steps, "Step %d of %d" % (state.global_step, state.max_steps), **self.numbers)

    def on_train_end(self, args, state, control, **k):
        if self.job:
            loss = self.numbers.get("eval_loss", self.numbers.get("loss"))
            self.job.done(open=args.output_dir if args.output_dir and os.path.isdir(args.output_dir) else None, note=None if loss is None else "Loss %.4g" % loss)
