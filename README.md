<p align="center"><img src="assets/logo.svg" width="112" alt="NVFreePower logo"></p>
<h1 align="center">NVFreePower</h1>
<p align="center">Raises the RTX 5070 Ti power limit on the Acer Predator PHN16S-71 from 115 W to up to 140 W.</p>
<p align="center"><img src="assets/screenshot.png" width="585" alt="The app at 115 W with 140 W selected, and all safety checks passed"></p>

> [!CAUTION]
> **Use this at your own risk.** It runs the GPU above the power limit Acer set for this laptop.
>
> - **Hardware wear:** more power puts more load and heat on the voltage regulators (VRMs) that feed the GPU. That can
>   shorten their life or damage the laptop, even if everything seems stable. The app can't measure VRM temperature.
> - **Driver problems:** you may get crashes, black screens or lost work. The override isn't an officially supported
>   setting, and any NVIDIA driver update could break it.
> - **Warranty:** damage caused by this may not be covered.
>
> **The author is not responsible for any damage, data loss, failed hardware, lost warranty or anything else that happens
> from using this app.** By using it, you accept these risks. It comes with no warranty of any kind; see the
> [license](LICENSE).

> [!IMPORTANT]
> **Only for one laptop:** Predator **PHN16S-71**, RTX 5070 Ti Laptop, GPU firmware **98.05.42.00.29**. The app refuses
> anything else. Don't remove those checks: the setting's position can differ in every firmware, so a wrong one could
> change something else.

## Use it

1. Download `NVFreePower.exe` from [Releases](../../releases/latest) and put it in a folder of its own. There's nothing to
   install. It isn't signed, so Windows may warn about it.
2. Choose a limit, click **Apply** and restart Windows (Restart, not Shut down).
3. Play or run a benchmark. If all is well, open the app and click **Keep**.

To undo it, choose **Factory** and restart.

## How it stays safe

- **One-restart trial.** A higher limit lasts for one restart unless you keep it. A one-time Windows task saves the old
  limit again a minute after that start, while the new one is already running. After a crash, the next start is back to normal.
- **Nothing is flashed.** It saves an override value that NVIDIA's driver reads from the registry.
- **Checked twice.** Laptop, GPU, firmware version and the values around the limit are checked before a change, and the GPU
  and firmware again as administrator. Every write is read back.
- **Hard limits.** Never below 115 W or above 140 W, and never over another program's override.
- **Administrator only when needed.** Windows asks when a change is saved, not when the app opens.

**If the screen stays black:** hold the power button, then start again. If it crashes within the first minute every time,
start Windows in Safe Mode, open the app and choose **Go back**.

A driver update can remove the override, or stop supporting it. The app then shows the factory limit.

## Build

```
dotnet publish App -c Release
dotnet run --project Tests
```

The tests use a throwaway registry key and never change the real limit.

---

Unofficial. Not made or endorsed by NVIDIA or Acer; their names belong to them. [MIT license](LICENSE).
