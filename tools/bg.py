import sys, cv2, numpy as np
from PIL import Image
src, out = sys.argv[1:3]
im = cv2.cvtColor(np.array(Image.open(src).convert("RGB")), cv2.COLOR_RGB2BGR)
h, w = im.shape[:2]
rects = [(870, 318, 1545, 364), (1460, 15, 1672, 66),                      # boutons fenetre
         (852, 428, 1220, 560), (1215, 436, 1554, 550),  # jouer, boutique
         (838, 586, 1576, 712), (838, 714, 1576, 840),   # cartes
         (8, 294, 290, 400), (45, 405, 250, 455), (45, 480, 250, 530), (45, 555, 250, 605), (30, 865, 115, 905)]
mask = np.zeros((h, w), np.uint8)
for x0, y0, x1, y1 in rects: mask[y0:y1, x0:x1] = 255
# Fond reconstruit a basse resolution (fumee lisse), puis grain repris de l'image
s = 6
small = cv2.resize(im, (w // s, h // s), interpolation=cv2.INTER_AREA)
m = cv2.dilate(cv2.resize(mask, (w // s, h // s), interpolation=cv2.INTER_NEAREST), np.ones((3, 3), np.uint8))
fill = cv2.inpaint(small, m, 9, cv2.INPAINT_TELEA)
fill = cv2.GaussianBlur(cv2.resize(fill, (w, h), interpolation=cv2.INTER_CUBIC), (0, 0), 9).astype(np.float32)
rng = np.random.default_rng(1)
fill += rng.normal(0, 1.2, (h, w, 1)).astype(np.float32)
a = cv2.GaussianBlur(cv2.dilate(mask, np.ones((9, 9), np.uint8)), (0, 0), 4).astype(np.float32)[..., None] / 255
a = np.maximum(a, (mask[..., None] > 0).astype(np.float32))
res = np.clip(im * (1 - a) + fill * a, 0, 255).astype(np.uint8)
cv2.imwrite(out, res, [cv2.IMWRITE_JPEG_QUALITY, 92])
# Icone : l'oeil, recadre
c = im[230:450, 350:570]
Image.fromarray(cv2.cvtColor(c, cv2.COLOR_BGR2RGB)).resize((256, 256), Image.LANCZOS).save(sys.argv[3], sizes=[(256, 256), (64, 64), (48, 48), (32, 32), (16, 16)])
Image.fromarray(cv2.cvtColor(c, cv2.COLOR_BGR2RGB)).save(sys.argv[4])
