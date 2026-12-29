"""For PyTorch Lightning: Trainer(callbacks=[FinishbellCallback()])"""
try:
    from lightning.pytorch.callbacks import Callback
except ImportError:
    from pytorch_lightning.callbacks import Callback
from . import Job


class FinishbellCallback(Callback):
    def __init__(self, title=None):
        self.title, self.job = title, None

    def on_train_start(self, trainer, module):
        if trainer.is_global_zero:
            self.job = Job(self.title or type(module).__name__)

    def on_train_batch_end(self, trainer, module, *a, **k):
        if not self.job:
            return
        total = trainer.estimated_stepping_batches
        numbers = {n: v for n, v in list(trainer.progress_bar_metrics.items()) if n != "v_num"}
        known = isinstance(total, int) and 0 < total
        self.job.update(min(1.0, trainer.global_step / total) if known else None, "Epoch %d  ·  step %d%s" % (trainer.current_epoch + 1, trainer.global_step, " of %d" % total if known else ""), **dict(list(numbers.items())[:2]))

    def on_exception(self, trainer, module, exception):
        if self.job:
            self.job.fail("Stopped" if isinstance(exception, KeyboardInterrupt) else "%s: %s" % (type(exception).__name__, exception))

    def on_train_end(self, trainer, module):
        if self.job:
            self.job.done()
