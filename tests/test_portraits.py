import json,hashlib,unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from PIL import Image,ImageDraw
from fm_app.portraits import prepare,prepare_batch,convert_to_png,load_image,MODELS
class PortraitTests(unittest.TestCase):
 def test_models_match_manifest(self):
  for item in json.loads((MODELS/'manifest.json').read_text(encoding='utf-8')):
   with self.subTest(file=item['file']):self.assertEqual(hashlib.sha256((MODELS/item['file']).read_bytes()).hexdigest(),item['sha256'])
 def test_manual_crop_preserves_input_and_alpha(self):
  with TemporaryDirectory() as tmp:
   root=Path(tmp);source=root/'source.png';Image.new('RGBA',(600,800),(10,80,20,90)).save(source);before=source.read_bytes()
   r=prepare({'photo':str(source),'detect':False,'zoom':1.5},root);result=Image.open(r['preview']);self.assertEqual(result.size,(512,512));self.assertEqual(result.getextrema()[3],(90,90));self.assertEqual(source.read_bytes(),before)
 def test_no_face_requires_explicit_manual_mode(self):
  with TemporaryDirectory() as tmp:
   source=Path(tmp)/'source.png';Image.new('RGB',(100,100),'white').save(source)
   with self.assertRaisesRegex(ValueError,'único rostro'):prepare({'photo':str(source)},tmp)
 def test_local_background_model_produces_a_real_alpha_matte(self):
  with TemporaryDirectory() as tmp:
   source=Path(tmp)/'subject.png';image=Image.new('RGB',(400,600),'white');draw=ImageDraw.Draw(image);draw.ellipse((130,40,270,210),fill=(160,100,70));draw.rounded_rectangle((80,200,320,590),radius=50,fill=(25,70,130));image.save(source)
   r=prepare({'photo':str(source),'detect':False,'remove_background':True},tmp)
   with Image.open(r['preview']) as result:
    lo,hi=result.getextrema()[3];self.assertLess(lo,50);self.assertGreater(hi,200)
 def test_invalid_crop_is_rejected(self):
  with TemporaryDirectory() as tmp:
   source=Path(tmp)/'source.png';Image.new('RGB',(100,100),'white').save(source)
   with self.assertRaises(ValueError):prepare({'photo':str(source),'detect':False,'zoom':float('nan')},tmp)
 def test_webp_is_converted_to_png_and_original_webp_is_deleted(self):
  with TemporaryDirectory() as tmp:
   root=Path(tmp);source=root/'jugador.webp';Image.new('RGBA',(300,400),(200,30,40,120)).save(source,'WEBP',lossless=True)
   work=root/'job';work.mkdir()
   first=convert_to_png({'photo':str(source)},work);self.assertEqual(Path(first['png']),root/'jugador.png');self.assertTrue(first['deleted_source']);self.assertFalse(source.exists())
   with Image.open(first['png']) as out:self.assertEqual(out.format,'PNG');self.assertEqual(out.size,(300,400));self.assertEqual(out.getpixel((10,10)),(200,30,40,120))
   first_bytes=Path(first['png']).read_bytes()
   Image.new('RGBA',(300,400),(10,20,30,255)).save(source,'WEBP',lossless=True)
   second=convert_to_png({'photo':str(source)},work);self.assertEqual(Path(second['png']),root/'jugador (2).png');self.assertTrue(second['deleted_source']);self.assertFalse(source.exists())
   self.assertEqual(Path(first['png']).read_bytes(),first_bytes)
   r=prepare({'photo':first['png'],'detect':False},work)
   with Image.open(r['preview']) as out:self.assertEqual(out.size,(512,512))
  with TemporaryDirectory() as tmp:
   png=Path(tmp)/'foto.png';Image.new('RGB',(10,10)).save(png)
   with self.assertRaises(ValueError):convert_to_png({'photo':str(png)},tmp)
 def test_batch_prepares_multiple_portraits_with_fallback_and_id_suggestions(self):
  with TemporaryDirectory() as tmp:
   root=Path(tmp);a=root/'2000468148.png';b=root/'foto_90012.png';c=root/'sin_id.png'
   Image.new('RGBA',(400,600),(30,90,140,200)).save(a);Image.new('RGB',(500,500),'white').save(b);Image.new('RGB',(200,200),'gray').save(c)
   before_a=a.read_bytes()
   res=prepare_batch({'photos':[str(a),str(b),str(c)],'detect':True,'fallback_manual':True},root)
   self.assertEqual(res['ok_count'],3);self.assertEqual(res['failed_count'],0)
   self.assertEqual([x['suggested_id'] for x in res['items']],['2000468148','90012',''])
   self.assertTrue(all(x['fallback'] for x in res['items']))
   self.assertEqual(a.read_bytes(),before_a)
   with Image.open(res['items'][0]['preview']) as out:self.assertEqual(out.size,(512,512))
   strict=prepare_batch({'photos':[str(a)],'detect':True,'fallback_manual':False},root)
   self.assertEqual(strict['failed_count'],1);self.assertIn('único rostro',strict['items'][0]['error'])
   with self.assertRaises(ValueError):prepare_batch({'photos':[]},root)
   with self.assertRaises(ValueError):prepare_batch({'photos':[str(a)]*101},root)
if __name__=='__main__':unittest.main()
