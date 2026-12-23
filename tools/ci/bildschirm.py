# Bildschirmauflösung des CI-Rechners umstellen
import ctypes
from ctypes import wintypes as w
class DEVMODE(ctypes.Structure):
    _fields_ = [("dmDeviceName", w.WCHAR * 32), ("dmSpecVersion", w.WORD), ("dmDriverVersion", w.WORD), ("dmSize", w.WORD), ("dmDriverExtra", w.WORD),
                ("dmFields", w.DWORD), ("x", w.LONG), ("y", w.LONG), ("o", w.DWORD), ("fo", w.DWORD), ("dmColor", ctypes.c_short), ("dmDuplex", ctypes.c_short),
                ("dmYResolution", ctypes.c_short), ("dmTTOption", ctypes.c_short), ("dmCollate", ctypes.c_short), ("dmFormName", w.WCHAR * 32), ("dmLogPixels", w.WORD),
                ("dmBitsPerPel", w.DWORD), ("dmPelsWidth", w.DWORD), ("dmPelsHeight", w.DWORD), ("dmDisplayFlags", w.DWORD), ("dmDisplayFrequency", w.DWORD),
                ("r", w.DWORD * 8)]
u = ctypes.windll.user32
mode = DEVMODE(); mode.dmSize = ctypes.sizeof(DEVMODE)
sizes, i = set(), 0
while u.EnumDisplaySettingsW(None, i, ctypes.byref(mode)):
    sizes.add((mode.dmPelsWidth, mode.dmPelsHeight)); i += 1
print("möglich:", sorted(sizes))
u.EnumDisplaySettingsW(None, -1, ctypes.byref(mode))
print("vorher:", mode.dmPelsWidth, mode.dmPelsHeight)
mode.dmPelsWidth, mode.dmPelsHeight, mode.dmFields = 1920, 1080, 0x80000 | 0x100000
print("Ergebnis:", u.ChangeDisplaySettingsW(ctypes.byref(mode), 0))
u.EnumDisplaySettingsW(None, -1, ctypes.byref(mode))
print("nachher:", mode.dmPelsWidth, mode.dmPelsHeight)
