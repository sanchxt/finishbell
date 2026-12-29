"""Real training runs on the processor, tiny ones, with the callbacks in addons/python. Run by a Python that has torch, transformers, accelerate and lightning."""
import os, sys, time, warnings; warnings.filterwarnings("ignore"); sys.path[:0] = ["addons/python", "tests"]
os.environ["CUDA_VISIBLE_DEVICES"] = ""
try: import torch
except ImportError: torch = None
which = sys.argv[1]
if torch: X = torch.randn(640, 16); Y = (X.sum(1, keepdim=True) > 0).float()
if which == "hf":
    import transformers as t; from finishbell.huggingface import FinishbellCallback
    c = t.BertConfig(vocab_size=100, hidden_size=32, num_hidden_layers=2, num_attention_heads=2, intermediate_size=64, num_labels=2); m = t.BertForSequenceClassification(c)
    d = [{"input_ids": torch.randint(0, 100, (24,)), "labels": torch.tensor(i % 2)} for i in range(1600)]
    t.Trainer(m, t.TrainingArguments(".scratch/train/bert-tiny", num_train_epochs=2, per_device_train_batch_size=8, logging_steps=20, save_strategy="no", report_to=[], use_cpu=True, disable_tqdm=True), train_dataset=d, callbacks=[FinishbellCallback()]).train()
elif which == "pl":
    import lightning as L; from finishbell.lightning import FinishbellCallback
    class TinyNet(L.LightningModule):
        def __init__(s): super().__init__(); s.n = torch.nn.Sequential(torch.nn.Linear(16, 32), torch.nn.ReLU(), torch.nn.Linear(32, 1))
        def training_step(s, b, i): time.sleep(.01); l = torch.nn.functional.binary_cross_entropy_with_logits(s.n(b[0]), b[1]); s.log("train_loss", l, prog_bar=True); return l
        def configure_optimizers(s): return torch.optim.Adam(s.parameters())
    L.Trainer(max_epochs=6, accelerator="cpu", logger=False, enable_checkpointing=False, enable_progress_bar=False, enable_model_summary=False, callbacks=[FinishbellCallback()]).fit(TinyNet(), torch.utils.data.DataLoader(torch.utils.data.TensorDataset(X, Y), batch_size=8))
elif which == "loop":
    from finishbell import track, Job
    for i in track(range(40), "Counting"): time.sleep(.05)
    for i in track(range(40), "Leaving early"):
        time.sleep(.02)
        if i == 9: break
    try:
        with Job("Breaks") as j: j.update(.4, loss=.123456, lr=3e-5); raise ValueError("bad batch")
    except ValueError: pass
