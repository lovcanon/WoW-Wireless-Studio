CC ?= cc
CFLAGS ?= -O2 -Wall -Wextra -std=c11
USB_CFLAGS := $(shell pkg-config --cflags libusb-1.0)
USB_LIBS := $(shell pkg-config --libs libusb-1.0)
GTK_CFLAGS := $(shell pkg-config --cflags gtk4 2>/dev/null)
GTK_LIBS := $(shell pkg-config --libs gtk4 2>/dev/null)

CORE_DIR := ../core
CORE_SRC := $(CORE_DIR)/wow_wireless_core.c
CORE_HDR := $(CORE_DIR)/include/wow_wireless_core.h

all: wwctl wwstudio

wwctl: wwctl.c ww_transport.c ww_transport.h $(CORE_SRC) $(CORE_HDR)
	$(CC) $(CFLAGS) -I$(CORE_DIR)/include $(USB_CFLAGS) -o $@ \
		wwctl.c ww_transport.c $(CORE_SRC) $(USB_LIBS)

wwstudio: wwstudio.c ww_transport.c ww_transport.h $(CORE_SRC) $(CORE_HDR)
	$(CC) $(CFLAGS) -I$(CORE_DIR)/include $(USB_CFLAGS) $(GTK_CFLAGS) -o $@ \
		wwstudio.c ww_transport.c $(CORE_SRC) $(USB_LIBS) $(GTK_LIBS)

.PHONY: all clean install-rules
clean:
	rm -f wwctl wwstudio

install-rules:
	install -m 0644 99-wow-wireless.rules /etc/udev/rules.d/99-wow-wireless.rules
	udevadm control --reload-rules
	udevadm trigger
